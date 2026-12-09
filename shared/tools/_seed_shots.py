import io, os, shutil, glob

root = r"D:\SalmonLauncher\.trial-data"
inst = os.path.join(root, "instances", "1.21.4-fabric")
shots = os.path.join(inst, "screenshots")
os.makedirs(shots, exist_ok=True)

sources = sorted(glob.glob(os.path.join(root, "themes", "wallpapers", "*.png")))
if not sources:
    raise SystemExit("no wallpaper png to reuse")

names = ["2026-11-27_21.14.03.png", "2026-11-27_21.15.40.png", "2026-11-28_10.02.11.png", "2026-11-28_10.03.52.png"]
for i, name in enumerate(names):
    src = sources[i % len(sources)]
    shutil.copyfile(src, os.path.join(shots, name))

# 另一个实例也放一张
inst2 = os.path.join(root, "instances", "1.20.1-forge")
shots2 = os.path.join(inst2, "screenshots")
os.makedirs(shots2, exist_ok=True)
shutil.copyfile(sources[-1], os.path.join(shots2, "2026-11-20_19.44.10.png"))

print("seeded:", sorted(os.listdir(shots)))
