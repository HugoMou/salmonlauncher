import json, io, os, sys

path = r"D:\SalmonLauncher\.trial-data\config\settings.json"
with io.open(path, "r", encoding="utf-8-sig") as f:
    data = json.load(f)

data["OnboardingCompleted"] = False
data["TermsAccepted"] = False

with io.open(path, "w", encoding="utf-8") as f:
    json.dump(data, f, ensure_ascii=False, indent=2)
print("onboarding reset:", data.get("OnboardingCompleted"), data.get("TermsAccepted"))
