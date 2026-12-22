# Sürümden sürüme performans

Her sürümde bütün dünya şablonları başsız çalıştırılır ve simülasyon saniyesinin kaç milisaniye hesap tuttuğu ölçülür (`--perf-check`). Bu süre aynı koşuda ölçülen sabit bir işlemci yüküne bölünür (384 × 384 matris çarpımı ve bir karekök-sinüs toplamı, tek iş parçacığı, beşin en iyisi; `cpu-1`): çıkan **puan** başka bir bilgisayarda ölçülmüş bir sürümle de karşılaştırılabilir. Puan küçüldükçe şablon hızlanmıştır. Her şablon kendi sürecinde ölçülür: en az 1,5 s ısınır, üç ölçümün en iyisi alınır; böylece bir şablonun geride bıraktığı (yöntemlerinin profili, yığın) sonrakinin süresine girmez.

Kalibrasyon yükü motordan bağımsızdır. Önceden 64 kutunun 1 s fiziğiydi: fizik yavaşladıkça kalibrasyon da yavaşladı (0.8.0'dan bu yana 134 ms'den 841 ms'ye) ve daha yavaş bir motor puanıyla daha hızlı göründü. Eski kalibrasyonla kaydedilmiş bir ölçüm yalnız aynı bilgisayarda ham sürelerle karşılaştırılır.

Her gönderimde CI aynı ölçümü `tools/perf/reference.json`'a karşı yapar ve yavaşlayan şablonu uyarı olarak yazar; buradaki geçmiş ise sürüm başına tek bir nokta tutar (`tools/perf/history.json`).

Referans her şablonun sürüm bilgisayarındaki en iyi düzeyidir (en hızlı beş sürümünün ortası) ve yerinde durur: yavaşlamadan sonra yeniden ölçülen bir taban yavaşlamayı içine alır, sürümden sürüme yüzde birkaçlık adımlar da hiç göze çarpmaz. Yalnız gerekçesi yazılarak yükseltilir. Bir koşunun bütünü, düştüğü makineye göre beşte bir hızlı ya da yavaş çıkabilir; bütün şablonların ortak payı önce ayrılır ve ayrıca yazılır.

Puanlar çekirdek sayısı aynı bilgisayarlar arasında karşılaştırılır. 0.8.0 ve 0.11.0 24 çekirdekte, sonraki sürümler sürüm iş akışının 4 çekirdeğinde ölçüldü; grafikte öbür bilgisayarın çizgisi gri. Tablo her ara sürümün son sayısını gösterir, hepsi grafikte ve `history.json`'dadır.

![Sürümden sürüme her şablonun puanı, her biri kendi küçük grafiğinde](../images/perf-history.svg)

Her sürümün puanı ve aynı çekirdek sayısındaki bir önceki sürüme göre değişimi:

<!-- perf-history:begin -->

| Şablon | 0.8.0 | 0.11.0 | 0.12.0 | 0.14.4 | 0.15.10 |
| --- | ---: | ---: | ---: | ---: | ---: |
| arazi-parkuru | 1,91 | 3,33 (+74 %) | 3,91 | 6,25 (+60 %) | 8,15 (+30 %) |
| buhar-kapak | — | 18,2 | 67,3 | 64,2 (−5 %) | 74,8 (+16 %) |
| camera-line | 2,09 | 2,49 (+19 %) | 3,85 | 2,64 (−31 %) | 3,54 (+34 %) |
| car | 1,44 | 2,41 (+67 %) | 3,13 | 3,01 (−4 %) | 3,56 (+18 %) |
| cloth | — | — | 48,4 | 46,3 (−4 %) | 21 (−55 %) |
| containers | 0,529 | 3,81 (+620 %) | 1,44 | 1,2 (−16 %) | 1,84 (+52 %) |
| displays | 5,39 | 5,86 (+9 %) | 9,94 | 7,45 (−25 %) | 10,7 (+43 %) |
| empty | 0,0203 | 0,0339 (+67 %) | 0,0381 | 0,0864 (+127 %) | 0,174 (+102 %) |
| esnek-govdeler | — | 140 | 134 | 43,5 (−68 %) | 14,6 (−67 %) |
| esp32-espnow | — | 8,14 | 7,5 | 4,91 (−35 %) | 5,78 (+18 %) |
| esp32-internet | — | 6,87 | 4,82 | 3,88 (−20 %) | 4,81 (+24 %) |
| esp32-mdns | — | 4,81 | 4,86 | 4,03 (−17 %) | 4,42 (+10 %) |
| esp32-neopixel | 1,53 | 2,95 (+94 %) | 2,08 | 1,95 (−6 %) | 2,49 (+28 %) |
| esp32-quad | 7,07 | 19,3 (+172 %) | 15,4 | 12,3 (−20 %) | 14,8 (+20 %) |
| factory-cell | 4,83 | 7,24 (+50 %) | 8,28 | 4,23 (−49 %) | 3,24 (−23 %) |
| glider | 4,14 | 7,98 (+93 %) | 4,37 | 4,05 (−7 %) | 2,39 (−41 %) |
| hydraulic-press | — | 1,78 | 2,95 | 2,86 (−3 %) | 3,11 (+9 %) |
| kagit-dusurme | — | 35 | 9,78 | 6,83 (−30 %) | 5,81 (−15 %) |
| kapali-atolye | 1,71 | 2,94 (+72 %) | 3,76 | 5,85 (+55 %) | 7,46 (+28 %) |
| kapali-gezgin | 6,8 | 9,95 (+46 %) | 9,87 | 8,24 (−17 %) | 9,79 (+19 %) |
| kizaran-tel | — | — | — | 1,49 | 2,26 (+51 %) |
| lake | — | — | 0,298 | 0,739 (+148 %) | 0,918 (+24 %) |
| lights | 2,04 | 2,27 (+11 %) | 4,29 | 4,06 (−5 %) | 4,74 (+17 %) |
| line-follower | 15,6 | 17,2 (+10 %) | 27,2 | 21,8 (−20 %) | 24,7 (+14 %) |
| mecanum | 2,1 | 5,55 (+164 %) | 6,86 | 5,74 (−16 %) | 6,81 (+19 %) |
| mini-drone | 3,38 | 10,5 (+209 %) | 5,13 | 14 (+173 %) | 8,56 (−39 %) |
| motor-glider | 7,42 | 13 (+76 %) | 13,6 | 7,55 (−45 %) | 8,87 (+17 %) |
| motor-wheel | 0,696 | 1,35 (+95 %) | 1,47 | 1,27 (−14 %) | 2,08 (+64 %) |
| production-line | — | 12 | 27,3 | 11,4 (−58 %) | 10 (−12 %) |
| prop-stand | 1,09 | 3,08 (+183 %) | 3,83 | 4,5 (+17 %) | 5,07 (+13 %) |
| ps5-car | 3,53 | 6,43 (+82 %) | 6,52 | 4,97 (−24 %) | 7,38 (+49 %) |
| ps5-plane | 11,2 | 20,6 (+84 %) | 23,3 | 16,7 (−29 %) | 12,6 (−24 %) |
| sarkac | 0,184 | 0,568 (+209 %) | 0,624 | 0,564 (−10 %) | 0,719 (+27 %) |
| scara-cell | 1,54 | 4,42 (+188 %) | 4,13 | 3,05 (−26 %) | 6,18 (+103 %) |
| sensor-rover | 7,12 | 8,38 (+18 %) | 13,7 | 11,7 (−15 %) | 13,1 (+13 %) |
| servo-arm | 4,92 | 7,07 (+44 %) | 10,7 | 8,79 (−18 %) | 11 (+26 %) |
| shell-box | 0,963 | 1,02 (+6 %) | 1,02 | 0,474 (−54 %) | 0,603 (+27 %) |
| solid-rocket | 2,48 | 2,92 (+18 %) | 2,73 | 1,99 (−27 %) | 1,75 (−12 %) |
| sonar | 0,422 | 0,504 (+20 %) | 0,513 | 0,641 (+25 %) | 0,867 (+35 %) |
| su-alti-robotu | — | — | 1,91 | 3,15 (+64 %) | 4,8 (+53 %) |
| su-bardagi | 26,1 | 42,6 (+63 %) | 94,6 | 90,3 (−5 %) | 100 (+11 %) |
| sugar-motor | 0,186 | 0,199 (+7 %) | 0,238 | 0,349 (+47 %) | 0,409 (+17 %) |
| surfaces | 0,0449 | 0,188 (+319 %) | 1 | 0,503 (−50 %) | 0,368 (−27 %) |
| toprak-alani | — | — | — | 6,27 | 8,09 (+29 %) |
| trafik-isigi | 3,96 | 5,69 (+44 %) | 6,37 | 5,22 (−18 %) | 5,43 (+4 %) |
| two-boards | 0,288 | 0,309 (+7 %) | 0,336 | 0,295 (−12 %) | 0,317 (+8 %) |
| water-rocket | 0,294 | 0,466 (+58 %) | 0,37 | 0,812 (+120 %) | 0,838 (+3 %) |
| wind-lab | 0,267 | 0,976 (+265 %) | 0,563 | 0,482 (−14 %) | 0,785 (+63 %) |
| z-axis | 24,2 | 38,4 (+59 %) | 38,5 | 39 (+1 %) | 33,1 (−15 %) |

<!-- perf-history:end -->

## Zayıf bir bilgisayarda

`tools/scripts/weak_machine.ps1` aynı denetimi bir iş nesnesinin içinde çalıştırır: 2 çekirdek, her biri bu bilgisayarın bir çekirdeğinin %30'u kadar (işlemci zamanına sert sınır), 4 GB bellek; uygulamanın başlattığı her süreç de aynı sınırın içindedir. Düşük donanımlı bir dizüstünü temsil eder. Tablo her şablonun gerçek zaman oranıdır (benzetim saniyesi / duvar saati saniyesi; 1, gerçek zamanla aynı hız). 6 Aralık'ta bu bilgisayarda (Core Ultra 9 275HX, 24 çekirdek) ölçüldü; ilk sütun sınırsız koşudur.

```powershell
powershell -ExecutionPolicy Bypass -File tools\scripts\weak_machine.ps1
powershell -ExecutionPolicy Bypass -File tools\scripts\weak_machine.ps1 -Cores 4 -Speed 0.5 -MemoryGB 8 -Filter car,scara-cell
```

| Şablon | Bu bilgisayar (24 çekirdek) | Zayıf makine (2 çekirdek × %30, 4 GB) |
|---|---:|---:|
| arazi-parkuru | 7,3 | 7,4 |
| buhar-kapak | 1,3 | 0,1 |
| camera-line | 10,0 | 9,2 |
| car | 9,9 | 1,2 |
| cloth | 0,4 | 0,2 |
| containers | 19,2 | 14,4 |
| displays | 3,8 | 0,7 |
| empty | 439 | 32,0 |
| esnek-govdeler | 0,5 | 0,3 |
| esp32-espnow | 5,0 | 0,4 |
| esp32-internet | 7,2 | 0,5 |
| esp32-mdns | 6,7 | 0,5 |
| esp32-neopixel | 13,2 | 2,1 |
| esp32-quad | 2,1 | 0,9 |
| factory-cell | 5,4 | 1,7 |
| glider | 8,0 | 4,4 |
| hydraulic-press | 10,4 | 2,1 |
| kagit-dusurme | 2,9 | 1,7 |
| kapali-atolye | 7,2 | 6,3 |
| kapali-gezgin | 2,1 | 0,9 |
| kizaran-tel | 12,3 | 12,5 |
| lake | 79,2 | 23,8 |
| lights | 5,7 | 3,4 |
| line-follower | 1,2 | 0,7 |
| mecanum | 4,0 | 1,5 |
| mini-drone | 0,9 | 0,3 |
| motor-glider | 2,6 | 0,9 |
| motor-wheel | 18,0 | 3,4 |
| production-line | 2,0 | 0,2 |
| prop-stand | 3,2 | 1,2 |
| ps5-car | 5,3 | 1,7 |
| ps5-plane | 1,2 | 0,5 |
| sarkac | 110 | 54,1 |
| scara-cell | 7,8 | 1,7 |
| sensor-rover | 2,1 | 0,8 |
| servo-arm | 2,7 | 0,6 |
| shell-box | 49,5 | 66,5 |
| solid-rocket | 7,0 | 7,0 |
| sonar | 48,4 | 4,7 |
| su-alti-robotu | 9,4 | 9,7 |
| su-bardagi | 0,7 | 0,1 |
| sugar-motor | 104 | 14,2 |
| surfaces | 28,2 | 24,3 |
| trafik-isigi | 5,7 | 1,4 |
| two-boards | 79,1 | 11,5 |
| water-rocket | 68,3 | 26,1 |
| wind-lab | 42,3 | 40,7 |
| z-axis | 0,6 | 0,1 |

Zayıf makinede gerçek zamanda ya da daha hızlı koşan şablonlar: 30 / 48. En yavaşları: `su-bardagi` (0,1×), `z-axis` (0,1×), `buhar-kapak` (0,1×), `cloth` (0,2×), `production-line` (0,2×), `esnek-govdeler` (0,3×); sıvılar, buhar, esnek gövdeler ve ESP32'nin ağ şablonları. Bir şablonun başsız denetimi en çok 0,21 GB bellek kullandı; pencereli uygulama buna arayüzü ve çizimi ekler. Asgari gereksinimler bu ölçümden: [Başlarken](../kullanim/01-baslarken.md).

## Yeni bir sürümün noktası

Sürüm iş akışı (`.github/workflows/release.yml`) ölçümü kendisi yapar ve `perf-run.json`'u sürümün yapıtları arasına koyar. Elle:

```powershell
RobotWinStudio.exe --perf-check perf.txt --perf-json perf-run.json
python tools/scripts/perf_history.py add perf-run.json --version 0.15.10
python tools/scripts/perf_history.py render
python tools/scripts/perf_history.py check
python tools/scripts/perf_history.py accept car --reason "neden yavaşladığı"
```

`add` koşuyu geçmişe ekler (aynı sürüm varsa yerine koyar), `render` bu sayfanın tablosunu ve grafiğini iki dilde yeniden yazar, `check` en yeni sürümü (ya da verilen bir koşuyu) referansla karşılaştırır ve %35'ten çok yavaşlayan şablonları adıyla yazar (çıkış kodu 1; sınır `--tolerance` ile değişir). Yavaşlamanın karşılığı varsa `accept` o şablonun yeni düzeyini gerekçesiyle referansa yazar.

İlk nokta (0.8.0) 28 Kasım'da, 0.8.0 yayımlanmadan iki gün önce bu bilgisayarda (24 çekirdek) ölçülen sürelerdir; puanı aynı bilgisayarda ölçülen yeni kalibrasyonla (49,7 ms) hesaplandı (`perf_history.py add … --calibration 49.69`). 0.11.0 noktası 2 Aralık'ta, 0.11.0'dan sonraki ana daldan (commit `28262da`) aynı bilgisayarda ölçüldü. İkisi arasında 44 şablonun 26'sı %25'ten çok yavaşladı; en çok `containers` (+%620), `surfaces` (+%319), `wind-lab` (+%265), `mini-drone` (+%209) ve `sarkac` (+%209).
