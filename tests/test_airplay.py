import asyncio
import re
import sys
import unittest
import tempfile
from pathlib import Path
from array import array
from types import SimpleNamespace
from unittest.mock import patch, AsyncMock
from xml.etree import ElementTree as ET

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "airplay"))
import sender
from receivers import Yamaha, MAIN, SECOND


class MockYamaha(Yamaha):
    def __init__(self):
        super().__init__("192.168.1.7", SECOND)
        self.zones = {z: ET.fromstring(f"""<YAMAHA_AV RC="0"><{z}><Basic_Status>
          <Power_Control><Power>Standby</Power></Power_Control>
          <Volume><Mute>Off</Mute><Lvl><Val>-210</Val><Exp>1</Exp><Unit>dB</Unit></Lvl></Volume>
          <Input><Input_Sel>HDMI1</Input_Sel></Input></Basic_Status></{z}></YAMAHA_AV>""")
                      for z in (MAIN, SECOND)}

    def post(self, zone, body, method):
        if method == "PUT":
            xml = ET.fromstring(body)
            for node in xml.iter():
                if not len(node):
                    self.zones[zone].find(".//" + node.tag).text = node.text
        return ET.fromstring(ET.tostring(self.zones[zone]))


class AudioSink(asyncio.DatagramProtocol):
    def __init__(self):
        self.received = asyncio.Event()

    def datagram_received(self, data, addr):
        if len(data) == 1420 and data[12:16] == bytes.fromhex("12345678"):
            self.received.set()


class Tests(unittest.IsolatedAsyncioTestCase):
    async def test_standalone_remote(self):
        from remote import ReceiverRemote
        controller = ReceiverRemote("192.168.1.7", SECOND)
        controller.device = MockYamaha()
        self.assertEqual((await controller.command("read"))["power"], "Standby")
        await controller.command("On")
        self.assertEqual((await controller.command("down"))["level"], -220)
        self.assertEqual((await controller.command("mute"))["mute"], "On")
        self.assertEqual((await controller.device.status(MAIN)).findtext("Power_Control/Power"), "Standby")
        with self.assertRaises(RuntimeError):
            await controller.device.control("up")  # sender still requires AirPlay
        with self.assertRaises(ValueError):
            await controller.command("source", "HDMI9")
        sources = ET.fromstring("""<YAMAHA_AV><Zone_2><Input><Input_Sel_Item>
            <Item_1><Param>AV2</Param><RW>RW</RW><Title>Console</Title></Item_1>
            <Item_2><Param>AV3</Param><RW>R</RW></Item_2>
            </Input_Sel_Item></Input></Zone_2></YAMAHA_AV>""")
        with patch.object(controller.device, "post", return_value=sources):
            self.assertEqual((await controller.command("inputs"))["inputs"], {"AV2":"Console"})
        self.assertEqual((await controller.command("source","AV2"))["source"], "AV2")
        self.assertEqual((await controller.command("Standby"))["power"], "Standby")

    async def test_companion_remote(self):
        from remote import Television
        from unittest.mock import Mock
        tv = Television()
        service = SimpleNamespace(credentials="test-token", protocol=sender.Protocol.Companion)
        pairing = SimpleNamespace(begin=AsyncMock(), finish=AsyncMock(), pin=Mock(),
                                  has_paired=True, service=service, close=AsyncMock())
        config = SimpleNamespace(name="Test", identifier="id", address="192.168.1.4",
                                 services=[service], get_service=lambda p:service, set_credentials=Mock())
        atv = SimpleNamespace(remote_control=AsyncMock(), power=AsyncMock(), close=lambda: set())
        with patch("remote.pyatv.scan", AsyncMock(return_value=[config])), \
             patch("remote.pyatv.pair", AsyncMock(return_value=pairing)), \
             patch("remote.pyatv.connect", AsyncMock(return_value=atv)):
            self.assertIn("id", (await tv.command("scan"))["devices"])
            await tv.command("choose", "id")
            self.assertTrue((await tv.command("pair"))["pin"])
            with self.assertRaises(ValueError):
                await tv.command("pin", "no")
            saved = await tv.command("pin", "0042")
            pairing.pin.assert_called_once_with(42)
            await tv.command("connect", saved["saved"])
            config.set_credentials.assert_called_once_with(sender.Protocol.Companion, "test-token")
            await tv.command("select")
            await tv.command("On")
            atv.remote_control.select.assert_awaited_once()
            atv.power.turn_on.assert_awaited_once()
            await tv.command("forget")
            self.assertIsNone(tv.atv)
            with self.assertRaises(ValueError):
                await tv.command("select")

    async def test_yamaha(self):
        avr = MockYamaha()
        await avr.prepare()
        self.assertEqual((await avr.status(MAIN)).findtext("Volume/Mute"), "On")
        await avr.route()
        self.assertEqual(await avr.control("up"), (-200, "Off"))
        self.assertEqual(await avr.control("up"), (-200, "Off"))
        self.assertEqual(await avr.control("down"), (-210, "Off"))
        self.assertEqual(await avr.control("mute"), (-210, "On"))
        await avr.restore()
        for zone in (MAIN, SECOND):
            basic = await avr.status(zone)
            self.assertEqual(basic.findtext("Power_Control/Power"), "Standby")
            self.assertEqual(basic.findtext("Input/Input_Sel"), "HDMI1")
        self.assertEqual((await avr.status(MAIN)).findtext("Volume/Mute"), "Off")

    async def test_no_override(self):
        avr = MockYamaha()
        await avr.prepare()
        await avr.route()
        await avr.put(SECOND, "Input/Input_Sel", "TUNER")
        with self.assertRaises(RuntimeError):
            await avr.control("mute")
        await avr.restore()
        self.assertEqual((await avr.status(SECOND)).findtext("Input/Input_Sel"), "TUNER")
        self.assertEqual((await avr.status(SECOND)).findtext("Power_Control/Power"), "On")

    def test_downmix(self):
        for channels in (3, 4, 5, 6, 8, 16):
            frames = array("h", [500, -500] + [0]*(channels-2)).tobytes()*10
            self.assertEqual(sender.stereo(frames, channels), array("h", [500, -500]*10).tobytes())
        for channels in (6, 8):
            frames = array("h", [0, 0, 10000, 16000]+[0]*(channels-4)).tobytes()
            self.assertEqual(list(array("h", sender.stereo(frames, channels))), [7071, 7071])
        self.assertEqual(sender.stereo(bytes.fromhex("1234"), 1), bytes.fromhex("12341234"))

    def test_pair(self):
        frames = array("h", [10, 20, 30, 40, 50, 60, 70, 80]).tobytes()
        self.assertEqual(array("h", sender.stereo(frames, 4, 2)).tolist(), [30, 40, 70, 80])
        with self.assertRaises(ValueError):
            sender.stereo(frames, 4, 3)

    async def test_multichannel_resampling(self):
        audio = sender.Loopback()
        audio.rate, audio.channels = 48000, 8
        block = array("h", [0, 0, 10000, 0, 0, 0, 0, 0]*480).tobytes()
        self.assertEqual(audio.capture(block, 480, None, 0), (None, 0))
        self.assertEqual(len(audio.data), 441*4)
        self.assertEqual(await audio.readframes(1), bytes.fromhex("1b9f1b9f"))

    async def test_resample(self):
        audio = sender.Loopback()
        audio.rate, audio.channels = 48000, 2
        for _ in range(100):
            audio.capture(bytes(480*4), 480, None, 0)
        self.assertEqual(len(audio.data), 44100)
        self.assertEqual(len(await audio.readframes(352)), 1408)
        with self.assertRaises(ValueError):
            sender.address("8.8.8.8")

    async def test_missing_discovery(self):
        host = "192.168.1.7"
        with tempfile.TemporaryDirectory() as tmp, patch.object(sender, "port_file", return_value=Path(tmp)/"cache"):
            with patch.object(sender, "discover", AsyncMock(return_value=[])):
                self.assertEqual(await sender.endpoint(host, True), (5000, {}, "default port"))
                device = SimpleNamespace(address=host, get_service=lambda _: SimpleNamespace(port=6600))
                sender.remember(device)
                self.assertEqual(await sender.endpoint(host, True), (6600, {}, "saved port"))
                with self.assertRaises(RuntimeError):
                    await sender.endpoint(host, False)

    async def test_timeout_retry(self):
        mock = AsyncMock(side_effect=[TimeoutError(), "connected"])
        with patch.object(sender, "http_connect", mock), patch.object(asyncio, "sleep", AsyncMock()):
            self.assertEqual(await sender.connect("192.168.1.5", 5000, "default port"), "connected")
            self.assertEqual(mock.await_count, 2)

    async def test_check_read_only(self):
        avr = MockYamaha()
        with patch.dict(sender.ADAPTERS, {"yamaha": lambda host, zone: avr}), \
             patch.object(sender, "endpoint", AsyncMock(return_value=(5000, {}, "default port"))), \
             patch.object(sender, "connect", AsyncMock(side_effect=RuntimeError("offline"))):
            with self.assertRaisesRegex(RuntimeError, "offline"):
                await sender.check(avr.host, "yamaha", SECOND)
            self.assertFalse(avr.started)
            self.assertFalse(avr.before)
            self.assertFalse(avr.muted_main)

    async def test_stream(self):
        await self.simulate(None)

    async def test_follow_default(self):
        endpoints = iter([(2, 48000), (8, 44100)])
        closed = []

        def open_device(audio, stack):
            audio.channels, audio.rate = next(endpoints)
            stack.callback(closed.append, audio.channels)
            audio.data.extend(bytes([audio.channels])*4)

        with patch.object(sender.Loopback, "open", open_device):
            playback = sender.DefaultPlayback(0)
            try:
                await playback.follow()
                self.assertEqual(await playback.readframes(1), bytes([2])*4)
                await playback.follow()
                self.assertEqual(closed, [2])
                self.assertEqual(await playback.readframes(1), bytes([8])*4)
            finally:
                playback.close()
        self.assertEqual(closed, [2, 8])

    async def test_legacy_stream(self):
        await self.simulate(AsyncMock())

    async def simulate(self, receiver):
        loop = asyncio.get_running_loop()
        udp, sink = await loop.create_datagram_endpoint(AudioSink, local_addr=("127.0.0.1", 0))
        port = udp.get_extra_info("sockname")[1]
        methods = []

        async def handle(reader, writer):
            try:
                while True:
                    request = (await reader.readuntil(b"\r\n\r\n")).decode()
                    size = re.search(r"Content-Length: (\d+)", request, re.I)
                    if size:
                        await reader.readexactly(int(size[1]))
                    methods.append(request.split()[0])
                    seq = re.search(r"CSeq: (\d+)", request, re.I)[1]
                    code = "404 Not Found" if methods[-1] in ("GET", "POST") else "200 OK"
                    reply = f"RTSP/1.0 {code}\r\nCSeq: {seq}\r\nSession: 42\r\n"
                    if methods[-1] == "SETUP":
                        reply += f"Transport: RTP/AVP/UDP;unicast;server_port={port};control_port={port};timing_port={port}\r\n"
                    writer.write((reply + "Content-Length: 0\r\n\r\n").encode())
                    await writer.drain()
            except asyncio.IncompleteReadError:
                pass
            finally:
                writer.close()

        server = await asyncio.start_server(handle, "127.0.0.1", 0)
        service = SimpleNamespace(port=server.sockets[0].getsockname()[1], properties={})
        device = SimpleNamespace(address="127.0.0.1", get_service=lambda _: service)

        def fake_capture(audio, stack):
            audio.rate, audio.channels = 44100, 2
            audio.stream = SimpleNamespace(is_active=lambda: True)
            audio.capture(bytes.fromhex("34127856") * 4000, 4000, None, 0)

        with patch.object(sender, "discover", AsyncMock(return_value=[device])), patch.object(sender.Loopback, "open", fake_capture):
            task = asyncio.create_task(sender.play("127.0.0.1", receiver, asyncio.Queue()))
            try:
                await asyncio.wait_for(sink.received.wait(), 3)
                await asyncio.sleep(.8 if receiver else .15)
            finally:
                task.cancel()
                try:
                    await task
                except asyncio.CancelledError:
                    pass
                udp.close()
                server.close()
                await server.wait_closed()
        if receiver:
            self.assertNotIn("GET", methods)
            self.assertNotIn("POST", methods)
            receiver.route.assert_awaited_once()
        for method in ("ANNOUNCE", "SETUP", "RECORD", "TEARDOWN"):
            self.assertIn(method, methods)


if __name__ == "__main__":
    unittest.main()
