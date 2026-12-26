"""One local, line-oriented remote session. No credentials in command arguments."""
import asyncio
import json
import sys
import pyatv
from pyatv.const import Protocol
from receivers import Yamaha, MAIN, SECOND


class ReceiverRemote:
    def __init__(self, host, zone):
        if zone not in (MAIN, SECOND):
            raise ValueError("Unknown zone")
        self.device = Yamaha(host, zone)
        self.inputs = {}

    async def command(self, action, value=""):
        avr = self.device
        z = avr.zone
        if action == "inputs":
            tree = await asyncio.to_thread(avr.post, z, "<Input><Input_Sel_Item>GetParam</Input_Sel_Item></Input>", "GET")
            self.inputs = {n.findtext("Param"): n.findtext("Title") or n.findtext("Src_Name") or n.findtext("Param")
                           for n in tree.findall(z+"/Input/Input_Sel_Item/*")
                           if n.findtext("Param") and "W" in n.findtext("RW", "")}
            return dict(inputs=self.inputs)
        if action == "source":
            if value not in self.inputs:
                raise ValueError("Select an available source")
            await avr.put(z, "Input/Input_Sel", value)
        elif action in ("On", "Standby"):
            await avr.put(z, "Power_Control/Power", action)
        elif action in ("up", "down", "mute"):
            await avr.control(action, require_airplay=False)
        elif action != "read":
            raise ValueError("Unknown receiver control")
        state = await avr.status(z)
        level = state.find("Volume/Lvl")
        db = None
        if level is not None and level.findtext("Unit") == "dB" and level.findtext("Exp") == "1":
            db = int(level.findtext("Val"))
        return dict(power=state.findtext("Power_Control/Power"), mute=state.findtext("Volume/Mute"),
                    level=db, source=state.findtext("Input/Input_Sel_Item_Info/Title") or state.findtext("Input/Input_Sel"))

    async def close(self):
        pass


class Television:
    keys = {"up", "down", "left", "right", "select", "home", "menu", "play_pause",
            "previous", "next", "volume_up", "volume_down"}

    def __init__(self):
        self.devices = {}
        self.atv = self.pairing = self.config = None

    async def close(self):
        if self.pairing:
            pairing, self.pairing = self.pairing, None
            await pairing.close()
        if self.atv:
            atv, self.atv = self.atv, None
            await asyncio.gather(*atv.close(), return_exceptions=True)

    async def command(self, action, value=""):
        loop = asyncio.get_running_loop()
        if action == "scan":
            await self.close()
            configs = await pyatv.scan(loop, timeout=4, protocol={Protocol.Companion, Protocol.AirPlay})
            self.devices = {c.identifier: c for c in configs if c.identifier and c.get_service(Protocol.Companion)}
            return dict(devices={key: f"{c.name}  ({c.address})" for key, c in self.devices.items()})
        if action == "choose":
            await self.close()
            self.config = self.devices[value]
            for service in self.config.services:
                service.enabled = service.protocol == Protocol.Companion
            return dict(selected=True)
        if action == "pair":
            await self.close()
            self.pairing = await pyatv.pair(self.config, Protocol.Companion, loop, name="EarTap")
            await self.pairing.begin()
            return dict(pin=True)
        if action == "pin":
            if not self.pairing or len(value) != 4 or not value.isdecimal():
                raise ValueError("Enter the four digits on the TV")
            try:
                self.pairing.pin(int(value))
                await self.pairing.finish()
                if not self.pairing.has_paired:
                    raise ValueError("Pairing failed")
                return dict(saved=self.pairing.service.credentials)
            finally:
                await self.close()
        if action == "connect":
            await self.close()
            self.config.set_credentials(Protocol.Companion, value)
            self.atv = await pyatv.connect(self.config, loop)
            return dict(connected=True)
        if action == "forget":
            await self.close()
            return dict(selected=True)
        if not self.atv:
            raise ValueError("Connect first")
        if action in self.keys:
            await getattr(self.atv.remote_control, action)()
        elif action in ("On", "Standby"):
            await (self.atv.power.turn_on() if action == "On" else self.atv.power.turn_off())
        else:
            raise ValueError("Unknown remote control")
        return dict(connected=True)


async def serve(args):
    remote = Television() if args == ["tv"] else ReceiverRemote(*args)
    try:
        while line := await asyncio.to_thread(sys.stdin.readline):
            try:
                request = json.loads(line)
                reply = await asyncio.wait_for(remote.command(request["action"], request.get("value", "")), 16)
            except Exception as exc:
                # Pairing data must never appear in diagnostics.
                reply = dict(error=type(exc).__name__ if isinstance(remote, Television) else str(exc) or type(exc).__name__)
            print(json.dumps(reply, ensure_ascii=True), flush=True)
    finally:
        await remote.close()
