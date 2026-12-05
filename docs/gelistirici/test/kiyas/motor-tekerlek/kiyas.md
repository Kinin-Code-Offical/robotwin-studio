# Pil, motor ve tekerlek: şablon ile sıfırdan kurulan

Aynı ölçümler, 4 s, 5 ms örnek, tek tohum; her dünya kendi nesne adlarıyla (`spec-sablon.json`, `spec-sifirdan.json`).

| Ölçüm | Şablon | Sıfırdan | Fark |
|---|---|---|---|
| Tekerlek dönüş periyodu, roll (s) | 0.144537037 | 0.286923077 | +0.1424 (+98.5 %) |
| Tekerlek dönüş periyodu, pitch (s) | 0.28635272 | 0.286660483 | +0.0003078 (+0.1 %) |
| Tekerlek dönüş periyodu, yaw (s) | 0.0790625 | 0.286666667 | +0.2076 (+262.6 %) |
| Tekerlek merkezi hız en çok (m/s) | 0.714939002 | 3.0126088E-08 | -0.7149 (-100.0 %) |
| Tekerlek yükseklik ortalama (m) | 0.0612302404 | 0.0711956934 | +0.009965 (+16.3 %) |
| Tekerlek eğiklik ortalama (°) | 90.0903811 | 90 | -0.09038 (-0.1 %) |
| Motor yükseklik aralığı (m) | 3.65394624E-05 | 4.42320102E-05 | +7.693e-06 (+21.1 %) |
| Motor hız en çok (m/s) | 5.14784367E-19 | 1.36853492E-18 | +8.538e-19 (+165.8 %) |

Çıkış kodları: şablon 0, sıfırdan 0. Boş hücre: ölçüm o dünyada oluşmadı (dönmeyen tekerleğin periyodu yok).
