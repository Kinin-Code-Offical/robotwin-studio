# Pil, motor ve tekerlek: şablon ile sıfırdan kurulan

Aynı ölçümler, 4 s, 5 ms örnek, tek tohum; her dünya kendi nesne adlarıyla (`spec-sablon.json`, `spec-sifirdan.json`).

| Ölçüm | Şablon | Sıfırdan | Fark |
|---|---|---|---|
| Tekerlek dönüş periyodu, roll (s) | 0.144537037 |  | – |
| Tekerlek dönüş periyodu, pitch (s) | 0.28635272 |  | – |
| Tekerlek dönüş periyodu, yaw (s) | 0.0790625 |  | – |
| Tekerlek merkezi hız en çok (m/s) | 0.714939002 | 0.0628024987 | -0.6521 (-91.2 %) |
| Tekerlek yükseklik ortalama (m) | 0.0612302404 | 5.24872087E-05 | -0.06118 (-99.9 %) |
| Tekerlek eğiklik ortalama (°) | 90.0903811 | 0.401567296 | -89.69 (-99.6 %) |
| Motor yükseklik aralığı (m) | 3.65394624E-05 | 0.000375320208 | +0.0003388 (+927.2 %) |
| Motor hız en çok (m/s) | 5.14784367E-19 | 2.02947325E-17 | +1.978e-17 (+3842.4 %) |

Çıkış kodları: şablon 0, sıfırdan 0. Boş hücre: ölçüm o dünyada oluşmadı (dönmeyen tekerleğin periyodu yok).
