"""Receiver adapters implement prepare, route, control and restore."""
import asyncio
import http.client
from xml.etree import ElementTree as ET

MAIN, SECOND = "Main_Zone", "Zone_2"


class Yamaha:
    def __init__(self, host, zone):
        self.host, self.zone = host, zone
        self.before = {}
        self.started = set()
        self.muted_main = False

    def post(self, zone, body, method):
        data = f'<YAMAHA_AV cmd="{method}"><{zone}>{body}</{zone}></YAMAHA_AV>'
        conn = http.client.HTTPConnection(self.host, timeout=2)
        try:
            conn.request("POST", "/YamahaRemoteControl/ctrl", data.encode(),
                         {"Content-Type": "text/xml; charset=UTF-8"})
            response = conn.getresponse()
            if response.status != 200:
                raise RuntimeError(f"Yamaha returned HTTP {response.status}")
            root = ET.fromstring(response.read(65536))
            if root.tag != "YAMAHA_AV" or root.get("RC") != "0":
                raise RuntimeError(f"Yamaha rejected {zone} command (RC {root.get('RC')})")
            return root
        except (OSError, http.client.HTTPException) as exc:
            detail = "timed out" if isinstance(exc, TimeoutError) else str(exc)
            raise ConnectionError(f"Yamaha {zone} {method} at {self.host}:80 {detail}. Check IP and Network Standby.") from exc
        finally:
            conn.close()

    async def status(self, zone):
        for attempt in range(2):
            try:
                xml = await asyncio.to_thread(self.post, zone, "<Basic_Status>GetParam</Basic_Status>", "GET")
                break
            except ConnectionError:
                if attempt:
                    raise
                await asyncio.sleep(.5)
        basic = xml.find(zone + "/Basic_Status")
        if basic is None or basic.findtext("Power_Control/Power") not in ("On", "Standby"):
            raise RuntimeError("No Yamaha status for " + zone)
        return basic

    async def put(self, zone, path, value):
        nodes = path.split("/")
        root = leaf = ET.Element(nodes[0])
        for name in nodes[1:]:
            leaf = ET.SubElement(leaf, name)
        if isinstance(value, int):
            for key, text in (("Val", str(value)), ("Exp", "1"), ("Unit", "dB")):
                ET.SubElement(leaf, key).text = text
        else:
            leaf.text = value
        await asyncio.to_thread(self.post, zone, ET.tostring(root, encoding="unicode"), "PUT")

    async def prepare(self):
        zones = [MAIN] if self.zone == MAIN else [MAIN, SECOND]
        for z in zones:
            self.before[z] = await self.status(z)
        for z in zones:
            if self.before[z].findtext("Power_Control/Power") != "On":
                await self.put(z, "Power_Control/Power", "On")
                self.started.add(z)
                for _ in range(12):
                    await asyncio.sleep(.5)
                    if (await self.status(z)).findtext("Power_Control/Power") == "On":
                        break
                else:
                    raise RuntimeError("Yamaha did not wake up")
            if z == MAIN and self.zone == SECOND:
                if (await self.status(z)).findtext("Volume/Mute") == "Off":
                    await self.put(z, "Volume/Mute", "On")
                    self.muted_main = True

    async def route(self):
        # RECORD selects AirPlay on the main zone. Zone 2 needs a separate selection.
        if self.zone == SECOND:
            main = await self.status(MAIN)
            if main.findtext("Volume/Mute") == "Off":
                await self.put(MAIN, "Volume/Mute", "On")
                self.muted_main = True
            source = main.findtext("Input/Input_Sel", "")
            await self.put(SECOND, "Input/Input_Sel", source if source.lower() == "airplay" else "AirPlay")

    async def control(self, command, require_airplay=True):
        status = await self.status(self.zone)
        if status.findtext("Power_Control/Power") != "On":
            raise RuntimeError("Receiver switched off")
        if require_airplay and status.findtext("Input/Input_Sel", "").lower() != "airplay":
            raise RuntimeError("Receiver is no longer on AirPlay")
        mute = status.findtext("Volume/Mute")
        level = status.find("Volume/Lvl")
        db = None
        if level is not None and level.findtext("Exp") == "1" and level.findtext("Unit") == "dB":
            db = int(level.findtext("Val"))
        if command == "mute" and mute in ("On", "Off"):
            await self.put(self.zone, "Volume/Mute", "Off" if mute == "On" else "On")
        elif command in ("up", "down") and db is not None:
            target = db + (10 if command == "up" else -10)
            if -805 <= target <= -200 or -805 <= target < db:
                await self.put(self.zone, "Volume/Lvl", target)
        else:
            return db, mute
        return await self.control("read", require_airplay)

    async def restore(self):
        failures = []
        for z in reversed(self.before):
            try:
                now = await self.status(z)
                old = self.before[z].findtext("Input/Input_Sel")
                current = now.findtext("Input/Input_Sel")
                if (current or "").lower() == "airplay" and old and old.lower() != "airplay":
                    await self.put(z, "Input/Input_Sel", old)
                if z == MAIN and self.muted_main and now.findtext("Volume/Mute") == "On":
                    await self.put(z, "Volume/Mute", "Off")
                if z in self.started and (current == old or (current or "").lower() == "airplay"):
                    await self.put(z, "Power_Control/Power", "Standby")
            except Exception as exc:
                failures.append(str(exc))
        if failures:
            raise RuntimeError("Check receiver settings: " + ", ".join(failures))


ADAPTERS = {"yamaha": Yamaha}
