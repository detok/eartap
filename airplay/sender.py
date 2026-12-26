"""Classic AirPlay sender, controlled by EarTap over standard I/O."""
import asyncio
import audioop
from array import array
import ipaddress
import sys
import os
import threading
from pathlib import Path
from contextlib import ExitStack, suppress
from concurrent.futures import ThreadPoolExecutor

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


def stereo(data, channels, pair=0):
    """Windows interleaved signed 16-bit PCM. Pair 0 follows common speaker layouts."""
    if channels < 1 or pair < 0 or pair * 2 > channels:
        raise ValueError(f"Selected pair unavailable on {channels}-channel output. Select Auto.")
    if channels == 1:
        return audioop.tostereo(data, 2, 1, 1)
    if channels == 2:
        return data
    samples = array("h", data)
    first = max(0, pair - 1) * 2
    left, right = samples[first::channels], samples[first+1::channels]
    if not pair and channels in (3, 4, 5, 6, 8):
        # FL, FR, optional center, optional LFE (excluded), surround pairs.
        # Keep full level for stereo material on a surround endpoint.
        if channels != 4:
            center = audioop.mul(samples[2::channels], 2, 2 ** -0.5)
            left = audioop.add(left, center, 2)
            right = audioop.add(right, center, 2)
        for i in range({3:3, 4:2, 5:3, 6:4, 8:4}[channels], channels, 2):
            left = audioop.add(left, audioop.mul(samples[i::channels], 2, .5), 2)
            right = audioop.add(right, audioop.mul(samples[i+1::channels], 2, .5), 2)
    return audioop.add(audioop.tostereo(left, 2, 1, 0), audioop.tostereo(right, 2, 0, 1), 2)


class Loopback:
    duration = 0

    def __init__(self, pair=0):
        self.pair = pair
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
        self.description = f"{device['name']} / {self.channels} ch / {self.rate} Hz"
        try:
            stereo(b"", self.channels, self.pair)
            self.stream = audio.open(format=pa.paInt16, channels=self.channels,
                                     rate=self.rate, input=True, input_device_index=device["index"],
                                     frames_per_buffer=self.rate // 100, stream_callback=self.capture)
        except Exception as exc:
            raise RuntimeError(f"{self.description}: {exc}") from exc
        stack.callback(self.stream.close)

    def capture(self, data, count, time, flags):
        try:
            data = stereo(data, self.channels, self.pair)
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


def port_file(host):
    directory = Path(sys.executable).parent.parent if getattr(sys, "frozen", False) else Path(__file__).parent
    return directory / ("raop-" + address(host) + ".port")


def remember(device):
    service = device.get_service(Protocol.RAOP)
    if service and 0 < service.port <= 65535:
        with suppress(OSError, ValueError):
            port_file(str(device.address)).write_text(str(service.port), encoding="ascii")
    return service


async def endpoint(host, yamaha):
    for target in (host, None):
        try:
            devices = await asyncio.wait_for(discover(target), 5)
        except OSError:
            continue
        for device in devices:
            if str(device.address) == host:
                service = remember(device)
                if service:
                    return service.port, service.properties, "discovered"
    if not yamaha:
        raise RuntimeError("No AirPlay discovery reply from " + host)
    # Only try a direct connection after Yamaha XML control has confirmed the host.
    with suppress(OSError, ValueError):
        port = int(port_file(host).read_text(encoding="ascii"))
        if 0 < port <= 65535:
            return port, {}, "saved port"
    return 5000, {}, "default port"


class YamahaSession(RtspSession):
    # Legacy receivers may ignore the optional Apple /info and /feedback HTTP calls.
    async def info(self):
        return {}


class YamahaV1(airplayv1.AirPlayV1):
    async def start_feedback(self):
        pass


async def connect(host, port, source):
    for attempt in range(2):
        try:
            return await asyncio.wait_for(http_connect(host, port), 4)
        except OSError as exc:
            if attempt:
                detail = "timed out" if isinstance(exc, TimeoutError) else str(exc)
                raise RuntimeError(f"AirPlay TCP {host}:{port} ({source}) {detail}") from exc
            await asyncio.sleep(1)


async def check(host, brand, zone):
    address(host)
    if brand != "plain":
        receiver = ADAPTERS[brand](host, zone)
        for name in ([MAIN, SECOND] if zone == SECOND else [MAIN]):
            state = await receiver.status(name)
            emit("Yamaha", name, state.findtext("Power_Control/Power"))
    port, _, source = await endpoint(host, brand != "plain")
    conn = await connect(host, port, source)
    try:
        reply = await asyncio.wait_for(RtspSession(conn).exchange("OPTIONS", "*", allow_error=True), 5)
        emit("AirPlay", source, port, "RTSP response", reply.code)
    except Exception as exc:
        raise RuntimeError(f"AirPlay TCP {port} open, OPTIONS failed: {exc or type(exc).__name__}") from exc
    finally:
        conn.close()


class DefaultPlayback:
    """Keep the RAOP clock running while WASAPI reopens on the new endpoint."""
    duration = 0

    def __init__(self, pair):
        self.pair = pair
        self.ready = asyncio.Event()
        self.source = None
        self.stack = ExitStack()
        self.worker = ThreadPoolExecutor(max_workers=1)

    def replace(self):
        self.stack.close()
        source = Loopback(self.pair)
        source.open(self.stack)
        return source

    async def follow(self):
        self.source = None
        for attempt in range(3):
            try:
                self.source = await asyncio.get_running_loop().run_in_executor(self.worker, self.replace)
                return
            except (OSError, LookupError, RuntimeError):
                if attempt == 2:
                    raise
                await asyncio.sleep(.5)

    async def readframes(self, count):
        if self.source is None:
            return bytes(count * 4)
        self.ready.set()
        return await self.source.readframes(count)

    def close(self):
        try:
            self.worker.submit(self.stack.close).result()
        finally:
            self.worker.shutdown()


async def play(host, receiver, commands, pair=0):
    audio = DefaultPlayback(pair)
    try:
        await audio.follow()
        await transmit(host, receiver, commands, audio)
    finally:
        audio.close()


async def transmit(host, receiver, commands, audio):
    if receiver:
        await receiver.prepare()
    port, properties, source = await endpoint(host, receiver is not None)
    conn = await connect(host, port, source)
    rtsp, ctx = (YamahaSession if receiver else RtspSession)(conn), StreamContext()
    protocol = YamahaV1 if receiver else airplayv1.AirPlayV1
    client = StreamClient(rtsp, ctx, protocol(ctx, rtsp), Settings())
    try:
        try:
            await asyncio.wait_for(client.initialize(properties), 12)
        except Exception as exc:
            raise RuntimeError(f"AirPlay setup {host}:{port} ({source}): {str(exc) or type(exc).__name__}") from exc
        if (ctx.sample_rate, ctx.channels, ctx.bytes_per_channel) != (44100, 2, 2):
            raise RuntimeError("Receiver requires an unsupported audio format")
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
                if not conn.transport or conn.transport.is_closing():
                    raise RuntimeError("Audio connection lost")
                try:
                    active = audio.source.stream.is_active()
                except OSError:
                    active = False
                if command == "follow" or not active:
                    await audio.follow()
                    emit("FOLLOWED")
                    if command == "follow":
                        command = "read"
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
    if args[0] == "remote":
        from remote import serve
        if args[1] != "tv":
            address(args[1])
        return await serve(args[1:])
    if args == ["self-test"]:
        import pyaudiowpatch
        from remote import Television
        assert Television()
        assert pyaudiowpatch.paInt16 and Settings() and StreamContext()
        return
    if args == ["scan"]:
        for dev in await discover():
            remember(dev)
            emit("FOUND", dev.address, dev.name)
        return
    if args[0] == "check":
        with ExitStack() as stack:
            capture = Loopback(int(args[4]) if len(args)>4 else 0)
            capture.open(stack)
            emit("PC", capture.description)
        return await check(*args[1:4])
    host, brand, zone = args[:3]
    pair = int(args[3]) if len(args)>3 else 0
    address(host)
    if zone not in (MAIN, SECOND):
        raise ValueError("Unknown zone")
    receiver = None if brand == "plain" else ADAPTERS[brand](host, zone)
    loop, commands, stop = asyncio.get_running_loop(), asyncio.Queue(8), asyncio.Event()

    def enqueue(command):
        if command == "follow" and commands.full():
            commands.get_nowait()
        if not commands.full():
            commands.put_nowait(command)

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
                if command in ("up", "down", "mute", "follow"):
                    loop.call_soon_threadsafe(enqueue, command)
        loop.call_soon_threadsafe(stop.set)

    threading.Thread(target=listen, daemon=True).start()
    task = asyncio.create_task(play(host, receiver, commands, pair))
    waiter = asyncio.create_task(stop.wait())
    try:
        await asyncio.wait((task, waiter), return_when=asyncio.FIRST_COMPLETED)
        if not task.done():
            task.cancel()
        try:
            await task
        except asyncio.CancelledError:
            pass
        except Exception as exc:
            emit("ERROR", str(exc) or "AirPlay playback: " + type(exc).__name__)
            raise SystemExit(1) from exc
    finally:
        waiter.cancel()
        emit("ENDING")
        if receiver:
            await receiver.restore()


if __name__ == "__main__":
    try:
        if sys.stdout:
            sys.stdout.reconfigure(encoding="utf-8")
        asyncio.run(run(sys.argv[1:]))
    except Exception as error:
        emit("ERROR", str(error) or type(error).__name__)
        sys.exit(1)
