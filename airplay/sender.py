"""Classic AirPlay sender, controlled by EarTap over standard I/O."""
import asyncio
import audioop
import ipaddress
import sys
import os
import threading
from contextlib import ExitStack, suppress

import pyatv
from pyatv.const import Protocol
from pyatv.protocols.raop import StreamClient, StreamContext, airplayv1, http_connect, RtspSession
from pyatv.settings import Settings
from receivers import ADAPTERS, MAIN, SECOND


def emit(*parts):
    try:
        print(" ".join(map(str, parts)).replace("\n", " ").replace("\r", " "), flush=True)
    except (BrokenPipeError, OSError):
        pass  # parent exited, still restore zones


def address(host):
    ip = ipaddress.IPv4Address(host)
    if not any(ip in ipaddress.ip_network(net) for net in ("192.168.0.0/16", "10.0.0.0/8", "172.16.0.0/12")):
        raise ValueError("Enter a private LAN IPv4 address")
    return str(ip)


async def discover(host=None):
    return await pyatv.scan(asyncio.get_running_loop(), timeout=3,
                            hosts=[host] if host else None, protocol=Protocol.RAOP)


class Loopback:
    duration = 0

    def __init__(self):
        self.ready = asyncio.Event()
        self.data = bytearray()
        self.lock = threading.Lock()
        self.state = None
        self.failed = False

    def open(self, stack):
        import pyaudiowpatch as pa
        audio = pa.PyAudio()
        stack.callback(audio.terminate)
        device = audio.get_default_wasapi_loopback()
        self.rate = int(device["defaultSampleRate"])
        self.channels = int(device["maxInputChannels"])
        if self.channels not in (1, 2):
            raise RuntimeError("Select a stereo Windows playback device before connecting")
        self.stream = audio.open(format=pa.paInt16, channels=self.channels,
                                 rate=self.rate, input=True, input_device_index=device["index"],
                                 frames_per_buffer=self.rate // 100, stream_callback=self.capture)
        stack.callback(self.stream.close)

    def capture(self, data, count, time, flags):
        try:
            if self.channels == 1:
                data = audioop.tostereo(data, 2, 1, 1)
            block, self.state = audioop.ratecv(data, 2, 2, self.rate, 44100, self.state)
            with self.lock:
                self.data.extend(audioop.byteswap(block, 2))
                del self.data[:-44100]  # cap at 250 ms, even during handshake
            return None, 0
        except Exception:
            self.failed = True
            return None, 2

    async def readframes(self, count):
        self.ready.set()
        if self.failed:
            raise RuntimeError("WASAPI capture failed")
        length = count * 4
        with self.lock:
            block = bytes(self.data[:length])
            del self.data[:length]
        return block.ljust(length, b"\0")


async def play(host, receiver, commands):
    if receiver:
        await receiver.prepare()
    devices = await discover(host) or await discover()
    service = next((d.get_service(Protocol.RAOP) for d in devices if str(d.address) == host), None)
    if service is None:
        raise RuntimeError("AirPlay not found. Check receiver power, network standby and LAN.")
    conn = await asyncio.wait_for(http_connect(host, service.port), 5)
    rtsp, ctx = RtspSession(conn), StreamContext()
    client = StreamClient(rtsp, ctx, airplayv1.AirPlayV1(ctx, rtsp), Settings())
    try:
        await asyncio.wait_for(client.initialize(service.properties), 10)
        if (ctx.sample_rate, ctx.channels, ctx.bytes_per_channel) != (44100, 2, 2):
            raise RuntimeError("Receiver requires an unsupported audio format")
        with ExitStack() as stack:
            audio = Loopback()
            audio.open(stack)
            stream = asyncio.create_task(client.send_audio(audio))
            try:
                async with asyncio.timeout(10):
                    while not audio.ready.is_set():
                        if stream.done():
                            await stream
                            raise RuntimeError("Playback ended during setup")
                        await asyncio.sleep(.05)
                if receiver:
                    await asyncio.sleep(.6)
                    await receiver.route()
                emit("READY")
                failures = 0
                command = "read"
                while True:
                    if stream.done():
                        await stream
                        raise RuntimeError("AirPlay stream ended")
                    if not conn.transport or conn.transport.is_closing() or not audio.stream.is_active():
                        raise RuntimeError("Audio connection lost")
                    if receiver:
                        try:
                            emit("LEVEL", *await receiver.control(command))
                            failures = 0
                        except Exception:
                            failures += 1
                            if failures >= 3:
                                raise
                    elif command == "read":
                        await asyncio.wait_for(rtsp.exchange("OPTIONS", "*", allow_error=True), 5)
                    try:
                        command = await asyncio.wait_for(commands.get(), 2)
                    except TimeoutError:
                        command = "read"
            finally:
                stream.cancel()
                with suppress(asyncio.CancelledError):
                    await asyncio.wait_for(stream, 4)
    finally:
        client.close()
        conn.close()


async def run(args):
    if args == ["scan"]:
        for dev in await discover():
            emit("FOUND", dev.address, dev.name)
        return
    host, brand, zone = args
    address(host)
    if zone not in (MAIN, SECOND):
        raise ValueError("Unknown zone")
    receiver = None if brand == "plain" else ADAPTERS[brand](host, zone)
    loop, commands, stop = asyncio.get_running_loop(), asyncio.Queue(8), asyncio.Event()

    def listen():
        pending = b""
        while True:
            chunk = os.read(sys.stdin.fileno(), 256)
            if not chunk:
                break
            pending += chunk
            *lines, pending = pending.split(b"\n")
            for line in lines:
                command = line.strip().decode("ascii", "ignore")
                if command in ("up", "down", "mute"):
                    loop.call_soon_threadsafe(lambda c=command: None if commands.full() else commands.put_nowait(c))
        loop.call_soon_threadsafe(stop.set)

    threading.Thread(target=listen, daemon=True).start()
    task = asyncio.create_task(play(host, receiver, commands))
    waiter = asyncio.create_task(stop.wait())
    try:
        await asyncio.wait((task, waiter), return_when=asyncio.FIRST_COMPLETED)
        if not task.done():
            task.cancel()
        with suppress(asyncio.CancelledError):
            await task
    finally:
        waiter.cancel()
        emit("ENDING")
        if receiver:
            await receiver.restore()


if __name__ == "__main__":
    try:
        asyncio.run(run(sys.argv[1:]))
    except Exception as error:
        emit("ERROR", str(error) or type(error).__name__)
        sys.exit(1)
