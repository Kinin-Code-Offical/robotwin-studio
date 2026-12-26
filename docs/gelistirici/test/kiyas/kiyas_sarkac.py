"""Pendulum: the template world against the one built from scratch, measured the same way headless.

The two worlds name their objects differently (the template "Sarkaç topu (Ø40 çelik)", the scratch build the part's name), so each
world gets the same measurements under its own names.

Usage: python -I kiyas_sarkac.py <RobotWinStudio.exe> <my world.rwworld> <my ball> <my arm> <out folder>
"""
import csv, json, os, socket, subprocess, sys, time

exe, mine, my_ball, my_arm, out = sys.argv[1:6]
os.makedirs(out, exist_ok=True)
template = os.path.join(out, "sablon-sarkac.rwworld")

# 1. the template as a file, through the API (no window)
port = 5617
api = subprocess.Popen([exe, "--api", str(port), "--token", "kiyas-sk", "--workdir", out], cwd=out)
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

    call(0, "hello", {"token": "kiyas-sk"})
    call(1, "world.load", {"example": "sarkac", "world": True, "language": "tr"})
    call(2, "world.save", {"path": template})
    sock.close()
finally:
    api.kill()
    api.wait()

# 2. the same measurements on both, each under its own names
MEASURES = [
    ("Top x aralığı (m)", "ball", "x", "range"),
    ("Top x periyodu (s)", "ball", "x", "period"),
    ("Top z aralığı (m)", "ball", "z", "range"),
    ("Top hız en çok (m/s)", "ball", "speed", "max"),
    ("Kol eğiklik en çok (°)", "arm", "tilt", "max"),
    ("Kol eğiklik en az (°)", "arm", "tilt", "min"),
]


def spec_for(names):
    return {
        "name": "sarkac-kiyas", "duration": 10, "sampleInterval": 0.005, "repeats": 1, "seed": 1,
        "firmware": False, "parallel": False,
        "metrics": [{"name": n, "source": names[who] + "." + key, "reduce": red} for n, who, key, red in MEASURES],
    }


worlds = (("Şablon", template, {"ball": "Sarkaç topu (Ø40 çelik)", "arm": "Sarkaç kolu (alüminyum lama)"}),
          ("Sıfırdan", mine, {"ball": my_ball, "arm": my_arm}))
results = {}
for label, world, names in worlds:
    folder = os.path.join(out, label)
    spec_path = os.path.join(out, "spec-" + ("sablon" if label == "Şablon" else "sifirdan") + ".json")
    with open(spec_path, "w", encoding="utf-8") as s:
        json.dump(spec_for(names), s, ensure_ascii=False, indent=2)
    code = subprocess.call([exe, "--experiment", spec_path, "--experiment-world", world, "--experiment-out", folder])
    rows = {}
    runs = os.path.join(folder, "runs.csv")   # one run: its values under the measurement's own name
    if os.path.exists(runs):
        with open(runs, encoding="utf-8-sig") as c:
            for row in csv.DictReader(c):
                rows = row
    results[label] = (code, rows, folder)

# 3. side by side
lines = ["# Sarkaç: şablon ile sıfırdan kurulan", "",
         "Aynı ölçümler, 10 s, 5 ms örnek, tek tohum; her dünya kendi nesne adlarıyla (`spec-sablon.json`, `spec-sifirdan.json`).", "",
         "| Ölçüm | Şablon | Sıfırdan | Fark |", "|---|---|---|---|"]
for n, _, _, _ in MEASURES:
    a = results["Şablon"][1].get(n, "")
    b = results["Sıfırdan"][1].get(n, "")
    try:
        fa, fb = float(a), float(b)
        diff = fb - fa
        pct = (" (%+.1f %%)" % (100 * diff / fa)) if fa != 0 else ""
        d = "%+.4g%s" % (diff, pct)
    except ValueError:
        d = "–"
    lines.append("| %s | %s | %s | %s |" % (n, a, b, d))
lines += ["", "Çıkış kodları: şablon %s, sıfırdan %s. Boş hücre: ölçüm o dünyada oluşmadı." % (results["Şablon"][0], results["Sıfırdan"][0])]
with open(os.path.join(out, "kiyas.md"), "w", encoding="utf-8") as m:
    m.write("\n".join(lines) + "\n")
print("\n".join(lines).encode("ascii", "replace").decode())
