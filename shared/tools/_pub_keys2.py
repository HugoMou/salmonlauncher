import io

p = r"D:\SalmonLauncher\src\SL.Core\Capabilities\Executors\KeyBindingStore.cs"
s = io.open(p, encoding="utf-8").read()
s = s.replace("internal static class KeyPresets", "public static class KeyPresets")
s = s.replace("internal static class KeyActions", "public static class KeyActions")
io.open(p, "w", encoding="utf-8", newline="").write(s)
print("ok")
