# Benchmarks / Kıyaslama dünyaları

Open benchmark worlds with their expected results, run headless through the API and checked against theory. Each `*.json`
is a world (a template by name, with edits) and an experiment whose metrics carry what theory gives (`theory`) and the range
a run must fall in (`accept`):

```powershell
python benchmarks/run.py --out benchmark-results
```

The folder gets each benchmark's tables (`runs.csv`, `summary.csv`, `report.md`, `experiment.json`, `junit.xml`), one
`junit.xml` for CI and `summary.md`: every metric measured, beside its theory, with the difference and the runs that passed.
The exit code is 0 when every run passed. The Python tests run the whole suite (`python/tests/test_benchmarks.py`).

| Benchmark | What it checks | Theory | Measured |
|---|---|---|---|
| `free-fall.json` | A 50 mm cube falls 0.5 m | √(2h/g) = 0.31928 s; g·t = 3.1392 m/s at 0.32 s | 0.31930 s (+0.005 %); 3.1286 m/s (−0.34 %, its air drag) |
| `pendulum.json` | The pendulum template's period from 30° | 2π√(I/(m·g·h)) · 2K(sin 15°)/π = 1.1091 s | 1.1080 s (−0.10 %) |
| `hydraulic-stroke.json` | A PLC-driven cylinder's stroke | Q/A = 0.14308 m/s; the relief valve's 110 bar | 0.14308 m/s; 110 bar; 200 mm in 1.41 s |
| `paper-drop.json` | An A4 sheet falling from 1.5 m at three tips | lands after 1.43 s (flat at its terminal speed), tips past 12°, lies still | 1.73, 1.78, 1.98 s; 18°, 28°, 58° |
| `pushed-block.json` | A 1 kg steel block pushed with 5 N against μ = 0.3 | a = F/m − μ·g: 0.2 m in 0.44097 s | 0.4407 s (−0.05 %) |
| `inclined-plane.json` | A block on a frictionless and on a μ = 0.2, 30° ramp | a = g·(sin θ − μ·cos θ): 0.4 m in 0.40386 and 0.49954 s | 0.4036 s (−0.05 %); 0.4993 s (−0.04 %) |
| `rolling-sphere.json` | A 1 kg Ø50 mm steel ball pushed with 5 N through its centre | a = F/(1.4·m): 0.3 m in 0.40988 s | 0.4100 s (+0.04 %) |
| `atwood.json` | 1 and 1.5 kg on a world rope over a hinged 1 kg pulley | a = (m₂ − m₁)·g/(m₁ + m₂ + m_p/2): 0.2 m in 0.49462 s | 0.4944 s (−0.05 %) |
| `mass-ratio-stack.json` | A 10 kg block on a 10 g steel shim (1000:1) | rests on the shim at 5 mm, nothing moves | 5.000 mm, the shim's path 0.000 mm |
| `heated-block.json` | A 100 g aluminium block in the air taking 20 W for 10 s | ΔT = P·t/(m·c) = 2.2297 K | 2.2281 K (−0.07 %) |
| `magnet-poles.json` | Coaxial N42 discs 100 mm apart, unlike and alike poles | the exact force of two discs (0.83 % under the dipoles'): 1 mm in 0.07725 s pulled, 0.07777 s pushed | 0.0776 s (+0.46 %); 0.0781 s (+0.45 %) |
| `cooling-ball.json` | A 25 mm aluminium ball at 80 °C in still 25 °C air | Yovanovich's law for any shape with radiation: 74.55 °C after 100 s | 74.59 °C |
| `terminal-speed.json` | A 40 mm, 2.7 g ball falling from 45 m | √(2·W/(ρ·C_D·A)) = 8.717 m/s, C_D by Clift and Gauvin | 8.703 m/s (−0.16 %) |
| `magnet-in-tube.json` | A 5.89 g N42 magnet in a Ø26 × 2 mm copper tube | its eddy drag σ·w·2π·a·v·∫B_ρ² dz carries its weight at 0.2479 m/s | 0.2481 m/s (+0.08 %) |
| `mutual-inductance.json` | Two coils 30 and 60 mm along the axis of a coil driven at 100 Hz, a third across it | ω·M·Î, M from Maxwell's formula for two loops over both windings: 6.2524 and 1.2416 mV; 0 across | 6.2465 and 1.2405 mV (−0.09 %); 0 |
| `heat-conduction.json` | 5 W through a soldered copper, steel, copper row of 20 mm cubes to 25 °C | Fourier's law through the steel, the solder and the copper, less the air's share: 30.722 °C | 30.731 °C |
| `friction-heat.json` | A copper disc turning against 0.2 N·m at 100 rad/s for 10 s, and a pair without friction | ΔT = τ·ω·t/(2·m·c) = 1.2987 K; 0 without friction | 1.2971 K (−0.13 %); 0 |
| `gear-pair.json` | A 20-tooth gear at 90°/s meshing with one of 40, 3 mm clear of another | a quarter turn in 1 s and, the other way, in 2 s; the gear taken apart stands | 1.0000 and 2.0000 s; 0 |

A benchmark file:

```json
{
  "name": "Free fall",
  "about": { "en": "…", "tr": "…" },
  "example": "empty",
  "edit": [ { "op": "add_body", "shape": "box", "size": [0.05, 0.05, 0.05], "position": [0, 0, 1.0], "name": "Cube" } ],
  "experiment": { "duration": 0.32, "sample_interval": 0.0005, "repeats": 1,
                  "metrics": [ { "name": "0.5 m down (s)", "source": "Cube.z", "reduce": "time <= 0.5", "theory": 0.31928, "accept": "0.3177 .. 0.3209" } ] }
}
```

`experiment` is an experiment as in the guide ([docs/en/guide/13-experiments.md](../docs/en/guide/13-experiments.md)): factors,
seeded repeats, metrics with their reductions (`time <= level`, `period`, `max` …), criteria and theory.

---

Beklenen sonuçlarıyla açık kıyaslama dünyaları: API üzerinden başsız çalıştırılır, teoriyle karşılaştırılır. Her `*.json` bir
dünya (adıyla bir şablon ve düzenlemeleri) ve ölçütleri teorinin verdiğini (`theory`) ve bir koşunun düşmesi gereken aralığı
(`accept`) taşıyan bir deneydir. `python benchmarks/run.py --out sonuclar` hepsini çalıştırır; klasöre her kıyaslamanın
tabloları, CI için tek bir `junit.xml` ve her ölçütü teorisinin yanında farkıyla gösteren `summary.md` yazılır. Her koşu
geçtiyse çıkış kodu 0'dır. Python testleri bütün paketi çalıştırır (`python/tests/test_benchmarks.py`). Tablo yukarıda:
serbest düşme (√(2h/g), havanın sürüklemesi), sarkacın periyodu (2π√(I/(m·g·h)) ve 30° düzeltmesi), PLC'li hidrolik
silindirin hızı (Q/A) ve emniyet basıncı, A4 kâğıdın üç eğimle düşüşü (sınırlar: çırpınma kaotiktir), sürtünmeye karşı itilen
blok (a = F/m − μ·g), sürtünmesiz ve sürtünmeli 30°'lik rampa, itilerek yuvarlanan bilye (a = F/1,4m), menteşeli makaradan
geçen dünya ipinde Atwood makinesi, 10 g'lık pulun üstünde 10 kg'lık blok, 20 W'la ısıtılan alüminyum blok (ΔT = P·t/(m·c)) ve zıt ya da aynı kutupları
karşılıklı N42 diskler (iki diskin kesin kuvveti; ters çevrilen disk çekmeyi itmeye çevirir), durgun havada soğuyan alüminyum
bilye, havada son hızına ulaşan top, bakır boruda girdap akımlarının tuttuğu mıknatıs, bir bobinin 30 ve 60 mm ötedeki eşlerinde
oluşturduğu gerilim (dik duran eşinde 0), lehimli üç küpten geçen 5 W (Fourier), sürtünen bir menteşenin ısıttığı disk ile yatağı ve
kavrayan dişli çifti (ayrılan dişli dönüşü aktarmaz).
