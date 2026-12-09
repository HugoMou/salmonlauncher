import json, io

path = r"D:\SalmonLauncher\.trial-data\config\settings.json"
with io.open(path, "r", encoding="utf-8-sig") as f:
    data = json.load(f)

data["OnboardingCompleted"] = True
data["TermsAccepted"] = True

with io.open(path, "w", encoding="utf-8") as f:
    json.dump(data, f, ensure_ascii=False, indent=2)
print("onboarding:", data.get("OnboardingCompleted"), data.get("TermsAccepted"))
