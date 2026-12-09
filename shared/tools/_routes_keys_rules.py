import io

p = r"D:\SalmonLauncher\src\SL.App\Navigation\PageCatalog.cs"
s = io.open(p, encoding="utf-8").read()

anchor = '        ["tools.backups"] = new("tools.backups", "备份中心", "把实例打包成归档，出问题随时回滚；支持整包、存档、模组、配置四种范围。", typeof(SL.App.Pages.BackupsPage)),\n'
add = ('        ["tools.keys"] = new("tools.keys", "快捷键", "查看全部键位绑定，检测冲突、换预设、导出键位表。", typeof(SL.App.Pages.KeysPage)),\n'
       '        ["tools.rules"] = new("tools.rules", "崩溃规则库", "维护崩溃诊断用的正则规则，可增删改、导入导出与试跑。", typeof(SL.App.Pages.RulesPage)),\n')
assert anchor in s
s = s.replace(anchor, anchor + add)

nav_anchor = '            new("tools.stats", "运行统计", "\\uE9D9"),\n'
nav_add = '            new("tools.keys", "快捷键", "\\uE765"),\n            new("tools.rules", "崩溃规则库", "\\uE9D5"),\n'
assert nav_anchor in s
s = s.replace(nav_anchor, nav_anchor + nav_add)

io.open(p, "w", encoding="utf-8", newline="").write(s)
print("ok")
