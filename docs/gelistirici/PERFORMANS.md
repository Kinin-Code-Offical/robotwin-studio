# Sürümden sürüme performans

Her sürümde bütün dünya şablonları başsız çalıştırılır ve simülasyon saniyesinin kaç milisaniye hesap tuttuğu ölçülür (`--perf-check`). Bu süre aynı koşuda ölçülen sabit bir işlemci yüküne bölünür (384 × 384 matris çarpımı ve bir karekök-sinüs toplamı, tek iş parçacığı, beşin en iyisi; `cpu-1`): çıkan **puan** başka bir bilgisayarda ölçülmüş bir sürümle de karşılaştırılabilir. Puan küçüldükçe şablon hızlanmıştır. Her şablon kendi sürecinde ölçülür: en az 1,5 s ısınır, üç ölçümün en iyisi alınır; böylece bir şablonun geride bıraktığı (yöntemlerinin profili, yığın) sonrakinin süresine girmez.

Kalibrasyon yükü motordan bağımsızdır. Önceden 64 kutunun 1 s fiziğiydi: fizik yavaşladıkça kalibrasyon da yavaşladı (0.8.0'dan bu yana 134 ms'den 841 ms'ye) ve daha yavaş bir motor puanıyla daha hızlı göründü. Eski kalibrasyonla kaydedilmiş bir ölçüm yalnız aynı bilgisayarda ham sürelerle karşılaştırılır.

Her gönderimde CI aynı ölçümü `tools/perf/baseline.json`'a karşı yapar ve yavaşlayan şablonu uyarı olarak yazar; buradaki geçmiş ise sürüm başına tek bir nokta tutar (`tools/perf/history.json`).

![Sürümden sürüme her şablonun puanı, her biri kendi küçük grafiğinde](../images/perf-history.svg)

Her sürümün puanı ve bir önceki sürüme göre değişimi:

<!-- perf-history:begin -->

| Şablon | 0.8.0 | 0.11.0 |
| --- | ---: | ---: |
| arazi-parkuru | 1,91 | 3,33 (+74 %) |
| buhar-kapak | — | 18,2 |
| camera-line | 2,09 | 2,49 (+19 %) |
| car | 1,44 | 2,41 (+67 %) |
| containers | 0,529 | 3,81 (+620 %) |
| displays | 5,39 | 5,86 (+9 %) |
| empty | 0,0203 | 0,0339 (+67 %) |
| esnek-govdeler | — | 140 |
| esp32-espnow | — | 8,14 |
| esp32-internet | — | 6,87 |
| esp32-mdns | — | 4,81 |
| esp32-neopixel | 1,53 | 2,95 (+94 %) |
| esp32-quad | 7,07 | 19,3 (+172 %) |
| factory-cell | 4,83 | 7,24 (+50 %) |
| glider | 4,14 | 7,98 (+93 %) |
| hydraulic-press | — | 1,78 |
| kagit-dusurme | — | 35 |
| kapali-atolye | 1,71 | 2,94 (+72 %) |
| kapali-gezgin | 6,8 | 9,95 (+46 %) |
| lights | 2,04 | 2,27 (+11 %) |
| line-follower | 15,6 | 17,2 (+10 %) |
| mecanum | 2,1 | 5,55 (+164 %) |
| mini-drone | 3,38 | 10,5 (+209 %) |
| motor-glider | 7,42 | 13 (+76 %) |
| motor-wheel | 0,696 | 1,35 (+95 %) |
| production-line | — | 12 |
| prop-stand | 1,09 | 3,08 (+183 %) |
| ps5-car | 3,53 | 6,43 (+82 %) |
| ps5-plane | 11,2 | 20,6 (+84 %) |
| sarkac | 0,184 | 0,568 (+209 %) |
| scara-cell | 1,54 | 4,42 (+188 %) |
| sensor-rover | 7,12 | 8,38 (+18 %) |
| servo-arm | 4,92 | 7,07 (+44 %) |
| shell-box | 0,963 | 1,02 (+6 %) |
| solid-rocket | 2,48 | 2,92 (+18 %) |
| sonar | 0,422 | 0,504 (+20 %) |
| su-bardagi | 26,1 | 42,6 (+63 %) |
| sugar-motor | 0,186 | 0,199 (+7 %) |
| surfaces | 0,0449 | 0,188 (+319 %) |
| trafik-isigi | 3,96 | 5,69 (+44 %) |
| two-boards | 0,288 | 0,309 (+7 %) |
| water-rocket | 0,294 | 0,466 (+58 %) |
| wind-lab | 0,267 | 0,976 (+265 %) |
| z-axis | 24,2 | 38,4 (+59 %) |

<!-- perf-history:end -->

## Yeni bir sürümün noktası

Sürüm iş akışı (`.github/workflows/release.yml`) ölçümü kendisi yapar ve `perf-run.json`'u sürümün yapıtları arasına koyar. Elle:

```powershell
RobotWinStudio.exe --perf-check perf.txt --perf-json perf-run.json
python tools/scripts/perf_history.py add perf-run.json --version 0.13.0
python tools/scripts/perf_history.py render
python tools/scripts/perf_history.py check --tolerance 25
```

`add` koşuyu geçmişe ekler (aynı sürüm varsa yerine koyar), `render` bu sayfanın tablosunu ve grafiğini iki dilde yeniden yazar, `check` en yeni sürümü bir öncekiyle karşılaştırır ve toleranstan çok yavaşlayan şablonları adıyla yazar (çıkış kodu 1).

İlk nokta (0.8.0) 28 Kasım'da, 0.8.0 yayımlanmadan iki gün önce bu bilgisayarda (24 çekirdek) ölçülen sürelerdir; puanı aynı bilgisayarda ölçülen yeni kalibrasyonla (49,7 ms) hesaplandı (`perf_history.py add … --calibration 49.69`). 0.11.0 noktası 2 Aralık'ta, 0.11.0'dan sonraki ana daldan (commit `28262da`) aynı bilgisayarda ölçüldü. İkisi arasında 44 şablonun 26'sı %25'ten çok yavaşladı; en çok `containers` (+%620), `surfaces` (+%319), `wind-lab` (+%265), `mini-drone` (+%209) ve `sarkac` (+%209).
