import json, io, os

path = r"D:\SalmonLauncher\.trial-data\config\servers.json"
data = {
    "Version": 1,
    "Servers": [
        {"Name": "Hypixel", "Address": "mc.hypixel.net", "Favorite": True,
         "AddedAt": "2026-11-01T10:00:00+08:00", "LastConnectedAt": None, "ConnectCount": 0},
        {"Name": "本地测试", "Address": "127.0.0.1:25565", "Favorite": False,
         "AddedAt": "2026-11-02T10:00:00+08:00", "LastConnectedAt": None, "ConnectCount": 0},
    ],
}
os.makedirs(os.path.dirname(path), exist_ok=True)
with io.open(path, "w", encoding="utf-8") as f:
    json.dump(data, f, ensure_ascii=False, indent=2)
print("wrote", path)
