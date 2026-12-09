import io, os

root = r"D:\SalmonLauncher\.trial-data\instances"
inst = os.path.join(root, "1.21.4-fabric")
os.makedirs(os.path.join(inst, "versions", "1.21.4-fabric"), exist_ok=True)
with io.open(os.path.join(inst, "versions", "1.21.4-fabric", "1.21.4-fabric.jar"), "wb") as f:
    f.write(b"PK\x03\x04fake jar bytes" * 200)

logs = os.path.join(inst, "logs")
os.makedirs(logs, exist_ok=True)

def block(start_day, start, end):
    return (
        "[%s %s.100] [main/INFO]: Setting user: Rio\n" % (start_day, start)
        + "[%s %s.200] [Render thread/INFO]: Backend library: LWJGL version 3.3.3\n" % (start_day, start)
        + "[%s %s.300] [Render thread/INFO]: Started serving on 25565\n" % (start_day, start)
        + "[%s %s.400] [Render thread/ERROR]: Failed to load shader pack\n" % (start_day, end)
    )

with io.open(os.path.join(logs, "latest.log"), "w", encoding="utf-8") as f:
    f.write(block("12Nov2026", "14:03:12", "15:41:55"))

with io.open(os.path.join(logs, "2026-11-20-1.log"), "w", encoding="utf-8") as f:
    f.write(block("20Nov2026", "09:10:00", "11:02:30"))

inst2 = os.path.join(root, "1.20.1-forge")
os.makedirs(os.path.join(inst2, "versions", "1.20.1-forge"), exist_ok=True)
with io.open(os.path.join(inst2, "versions", "1.20.1-forge", "1.20.1-forge.jar"), "wb") as f:
    f.write(b"PK\x03\x04fake" * 50)
os.makedirs(os.path.join(inst2, "mods"), exist_ok=True)
with io.open(os.path.join(inst2, "mods", "jei.jar"), "wb") as f:
    f.write(b"PK\x03\x04" + b"x" * 4000)

print("seeded instances")
