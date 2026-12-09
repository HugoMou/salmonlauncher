import io, os

home = r"D:\SalmonLauncher\.trial-data\java\temurin-21"
os.makedirs(os.path.join(home, "bin"), exist_ok=True)
with io.open(os.path.join(home, "bin", "java.exe"), "wb") as f:
    f.write(b"MZ fake")
with io.open(os.path.join(home, "release"), "w", encoding="utf-8") as f:
    f.write('IMPLEMENTOR="Eclipse Adoptium"\n')
    f.write('JAVA_VERSION="21.0.4"\n')
    f.write('OS_ARCH="x86_64"\n')

home2 = r"D:\SalmonLauncher\.trial-data\java\temurin-17"
os.makedirs(os.path.join(home2, "bin"), exist_ok=True)
with io.open(os.path.join(home2, "bin", "java.exe"), "wb") as f:
    f.write(b"MZ fake")
with io.open(os.path.join(home2, "release"), "w", encoding="utf-8") as f:
    f.write('IMPLEMENTOR="Eclipse Adoptium"\n')
    f.write('JAVA_VERSION="17.0.12"\n')
    f.write('OS_ARCH="x86_64"\n')

print("seeded", home, home2)
