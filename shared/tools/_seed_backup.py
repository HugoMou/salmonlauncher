import io, os, zipfile, datetime

root = r"D:\SalmonLauncher\.trial-data"
inst = os.path.join(root, "instances", "1.21.4-fabric")
os.makedirs(os.path.join(inst, "mods"), exist_ok=True)
os.makedirs(os.path.join(inst, "saves", "world"), exist_ok=True)
with io.open(os.path.join(inst, "mods", "fabric-api.jar"), "wb") as f:
    f.write(b"PK\x03\x04 fake jar")
with io.open(os.path.join(inst, "saves", "world", "level.dat"), "wb") as f:
    f.write(b"level")

backups = os.path.join(root, "backups")
os.makedirs(backups, exist_ok=True)
zip_path = os.path.join(backups, "1.21.4-fabric-20261201-101500-before-shaders.zip")
with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED) as z:
    z.writestr("mods/fabric-api.jar", "PK\x03\x04 fake jar")
    z.writestr("saves/world/level.dat", "level")

zip_path2 = os.path.join(backups, "1.20.1-forge-20261120-090000.zip")
with zipfile.ZipFile(zip_path2, "w", zipfile.ZIP_DEFLATED) as z:
    z.writestr("config/x.txt", "hello")

print("instance:", inst)
print("backups:", [os.path.basename(zip_path), os.path.basename(zip_path2)])
