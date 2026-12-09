import io

p = r"D:\SalmonLauncher\src\SL.Core\Capabilities\Executors\KeyBindingStore.cs"
s = io.open(p, encoding="utf-8").read()
s = s.replace("internal sealed record KeyBinding(", "public sealed record KeyBinding(")
s = s.replace("internal sealed record KeyConflict(", "public sealed record KeyConflict(")
s = s.replace("internal static class KeyBindingStore", "public static class KeyBindingStore")
s = s.replace("    internal static ", "    public static ")
io.open(p, "w", encoding="utf-8", newline="").write(s)
print("ok")
