"""Servo arm: the template world against the one built from scratch, measured the same way headless.

Usage: python -I kiyas.py <RobotWinStudio.exe> <my world.rwworld> <out folder>
"""
import csv, json, os, socket, subprocess, sys, time

exe, mine, out = sys.argv[1], sys.argv[2], sys.argv[3]
os.makedirs(out, exist_ok=True)
template = os.path.join(out, "sablon-servo-kol.rwworld")

# 1. the template as a file, through the API (no window)
port = 5599
api = subprocess.Popen([exe, "--api", str(port), "--token", "kiyas-1", "--workdir", out], cwd=out)
try:
    sock = None
    for _ in range(120):
        try:
            sock = socket.create_connection(("127.0.0.1", port), timeout=60)
            break
        except OSError:
            time.sleep(0.5)
    if sock is None:
        sys.exit("API did not start")
    f = sock.makefile("rw", encoding="utf-8", newline="\n")

    def call(i, method, params):
        f.write(json.dumps({"jsonrpc": "2.0", "id": i, "method": method, "params": params}) + "\n")
        f.flush()
        reply = json.loads(f.readline())
        if "error" in reply:
            sys.exit(method + ": " + json.dumps(reply["error"]))
        return reply.get("result")

    call(0, "hello", {"token": "kiyas-1"})
    call(1, "world.load", {"example": "servo-arm", "language": "tr"})
    call(2, "world.save", {"path": template})
    sock.close()
finally:
    api.kill()
    api.wait()

# 2. the same measurements on both
spec = {
    "name": "servo-kol-kiyas",
    "duration": 8, "sampleInterval": 0.01, "repeats": 1, "seed": 1, "firmware": True, "parallel": False,
    "metrics": [
        {"name": "Kol 1 dönüş aralığı (°)", "source": "Kol 1.yaw", "reduce": "range"},
        {"name": "Kol 1 dönüş en az (°)", "source": "Kol 1.yaw", "reduce": "min"},
        {"name": "Kol 1 dönüş en çok (°)", "source": "Kol 1.yaw", "reduce": "max"},
        {"name": "Kol 1 dönüş periyodu (s)", "source": "Kol 1.yaw", "reduce": "period"},
        {"name": "Kol 1 eğiklik en çok (°)", "source": "Kol 1.tilt", "reduce": "max"},
        {"name": "Kol 2 dönüş aralığı (°)", "source": "Kol 2.yaw", "reduce": "range"},
        {"name": "Kol 2 dönüş periyodu (s)", "source": "Kol 2.yaw", "reduce": "period"},
        {"name": "Kol 2 yükseklik ortalama (m)", "source": "Kol 2.z", "reduce": "mean"},
        {"name": "Kol 2 x aralığı (m)", "source": "Kol 2.x", "reduce": "range"},
        {"name": "Kol 2 y aralığı (m)", "source": "Kol 2.y", "reduce": "range"},
        {"name": "Kol 2 eğiklik en çok (°)", "source": "Kol 2.tilt", "reduce": "max"},
    ],
}
spec_path = os.path.join(out, "spec.json")
with open(spec_path, "w", encoding="utf-8") as s:
    json.dump(spec, s, ensure_ascii=False, indent=2)

results = {}
for label, world in (("Şablon", template), ("Sıfırdan", mine)):
    folder = os.path.join(out, label)
    code = subprocess.call([exe, "--experiment", spec_path, "--experiment-world", world, "--experiment-out", folder])
    rows = {}
    summary = os.path.join(folder, "summary.csv")
    if os.path.exists(summary):
        with open(summary, encoding="utf-8-sig") as c:
            for row in csv.DictReader(c):
                rows = row
    results[label] = (code, rows, folder)

# 3. side by side
lines = ["# Servo kol: şablon ile sıfırdan kurulan", "",
         "Aynı ölçümler, 8 s, 10 ms örnek, kartların kodu çalışıyor, tek tohum.", "",
         "| Ölçüm | Şablon | Sıfırdan | Fark |", "|---|---|---|---|"]
for m in spec["metrics"]:
    name = m["name"]
    def value(label):
        row = results[label][1]
        for k, v in row.items():
            if k and k.startswith(name):
                return v
        return ""
    a, b = value("Şablon"), value("Sıfırdan")
    try:
        d = float(b.replace(",", ".")) - float(a.replace(",", "."))
        diff = "%+.4g" % d
    except ValueError:
        diff = ""
    lines.append("| %s | %s | %s | %s |" % (name, a, b, diff))
lines.append("")
for label, (code, _, folder) in results.items():
    lines.append("- %s: çıkış kodu %d, klasör `%s`" % (label, code, folder))
report = os.path.join(out, "kiyas.md")
with open(report, "w", encoding="utf-8") as r:
    r.write("\n".join(lines) + "\n")
print("\n".join(lines))
