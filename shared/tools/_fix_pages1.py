import io

p = r"D:\SalmonLauncher\src\SL.App\Pages\RulesPage.xaml.cs"
s = io.open(p, encoding="utf-8").read()
s = s.replace('''        => SL.App.Instances.InstanceContext.Current?.InstanceId
           ?? Infrastructure.AppServices.Settings?.Current?.ActiveInstanceId
           ?? "";''',
'''        => SL.App.Instances.InstanceContext.CurrentId.Length > 0
            ? SL.App.Instances.InstanceContext.CurrentId
            : Infrastructure.AppServices.Settings?.Current?.ActiveInstanceId ?? "";''')
s = s.replace("Path.Combine(Boot.Runtime.Root", "Path.Combine(SL.Core.Boot.Runtime.Root")
io.open(p, "w", encoding="utf-8", newline="").write(s)

p = r"D:\SalmonLauncher\src\SL.App\Pages\KeysPage.xaml.cs"
s = io.open(p, encoding="utf-8").read()
s = s.replace("return KeyBindingStore.NameOf(action);", "return KeyActions.NameOf(action);")
s = s.replace("Path.Combine(Boot.Runtime.Root", "Path.Combine(SL.Core.Boot.Runtime.Root")
io.open(p, "w", encoding="utf-8", newline="").write(s)
print("ok")
