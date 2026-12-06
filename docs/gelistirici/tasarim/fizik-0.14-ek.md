# 0.14 fizik tasarımları (Test ve API oturumu)

Fizik oturumunun 0.14 maddelerinden Test ve API oturumuna geçenler (6 Aralık). Usul [fizik-0.14.md](fizik-0.14.md) belgesindekiyle aynı: her madde kısa bir başlıkla yazılır ve koda geçer. Başlıktaki kimlik yol haritasındaki kimliktir. Her başlık modeli, denklemleri, doğrulandığı referansı, testleri ve enerji defterine etkisini söyler.

## MOSFET ve sürücü anahtarlama kayıpları {#anahtarlama-kaybi}

Durum: yapıldı (6 Aralık).

**Önce.** Ayrıntılı MOSFET (`Mosfet`, geçici çözümde kapı kapasiteleriyle) anahtarlamanın kaybını kendiliğinden çözüyordu, ama ölçen yoktu, çıkış kapasitesi (C_oss) yoktu. Ortalama PWM katında (`AveragedPwmDriver`: TB6612, L298N, DRV8833, ESC, uçuş kontrolcüsü) anahtarlama kaybı `0,02·|I|` W'lık uydurma bir terimdi: frekansı, gerilimi, anahtarlama süresini bilmiyordu, kaynaktan da çekilmiyordu (ısıtıyordu ama enerji defterine girmiyordu).

**Model.**

- Ortalama kat: her PWM periyodunda anahtar iki kez tüm beslemeyi yük akımını taşıyarak geçer. Endüktif yükte, serbest dolaşım diyodu çıkışı kenetlerken kaybedilen enerji ½·V·I·(t_r + t_f) olur (sert anahtarlama tahmini). Kayıp P_sw = ½·V·I·(t_r + t_f)·f'dir. Akım iletim payına bölünür, ısı kaybındaki gibi.
- Kayıp kaynaktan çekilir: ½·I·(t_r + t_f)·f akımı girişten toprağa akar. Bu akım gerilimden bağımsızdır, bir önceki adımın akımıyla yazılır. Isıl duruma iletim kaybıyla birlikte girer.
- Verim η = P_çıkış / P_giriş'tir. P_giriş = V·(d·I + çekilen).
- Frekansın kaynağı, sırayla:
  1. Girişi süren mikrodenetleyici pininin PWM'i (`DigitalPin.PwmFrequency`; pin ortalamayla sürülse de).
  2. Girişte görülen kenarların periyodu (sinyal üreteci). Kenar iki periyot gelmezse unutulur.
  3. Katın kendi frekansı: BLHeli_S ESC 24 kHz, Betaflight'ın fırçalı motorları 16 kHz, API'den komutla sürülen kat.
- Tam açık ya da kapalıyken anahtarlama yoktur.
- Anahtarlama süreleri veri sayfalarından:

  | Sürücü | t_r + t_f | Kaynak |
  |---|---|---|
  | DRV8833 | 180 + 160 ns | 5 V, 16 Ω |
  | TB6612FNG | 24 + 41 ns | |
  | L298 | 0,7 µs yükselme + 0,2 µs düşme | kaynak akımı |
  | ESC | 50 ns | ölçülmedi: parametre `tsw` |
  | Fırçalı uçuş kontrolcüsü | 100 ns | ölçülmedi: kapıyı MCU pini doğrudan sürer |

- Ayrıntılı MOSFET: bir geçiş, kanalın doyumda (V_ds ≥ V_ov) akım taşıdığı aralıktır: açılışta akımın kenetten kanala geçişi ve Miller platosu, kapanışta tersi. Her geçişin enerjisi ∫P dt'dir: `LastSwitchingEnergy` (sinyal `ESW`), `Transitions`, `SwitchingEnergy`. `DrainSourceCapacitance` (C_ds = C_oss − C_rss) eklendi: kapalıyken beslemeye dolar, açılışta kanaldan boşalır.

**Doğrulama.**

- `MosfetSwitchingValidationTests.TheSwitchingEnergyFollowsTheGateChargeModel`. Kapı yükü devresi: R_g 10 Ω, C_gs 1,3 nF, C_gd 0,2 nF, 10 A kenetli, 24 V. Kapalı biçimle karşılaştırıldı:
  - açılış V_kenet·∫½K(v_g − V_th)² dt + ½·(V_kenet + V_ov)·(I + I_g)·t_p;
  - kapanış ½·(V_kenet + V_ov)·(I − I_g)·t_p + akımın kapıyla düşüşü.
- Sonuç: açılış 1,576 µJ (kuram 1,553, %+1,4), kapanış 1,751 µJ (kuram 1,755, %−0,2).
- 0,5 nF C_ds ile platoda kanal I ± I_g·(1 + C_ds/C_gd) taşır. Açılışa ½·C_ds·(V² − V_ov²) eklenir. Sonuç %+5,0 ve %+0,1.
- Doğrulama sayfasında `el.mosfet-eon`, `el.mosfet-eoff`.
- `SwitchingLossTests`:
  - kayıp ½·V·I·(t_r + t_f)·f'ye eşit;
  - kaynak çıkış + iletim + anahtarlama kadarını verir;
  - verim 1 − kayıplar/giriş;
  - on kat frekans on kat kayıp, tam açıkken sıfır;
  - ısıl denge 25 + R_th·(P_iletim + P_sw), 100 kHz'de 1 kHz'den sıcak;
  - frekans 490 Hz'lik PWM pininden ve 5 kHz'lik kare dalganın kenarlarından okunur.

**Enerji defteri.** Ortalama katın anahtarlama kaybı artık kaynaktan çekilir ve ısıya gider: kaynağın verdiği, yükün aldığıyla katın ısısının toplamına eşittir.

**Kalan / dışarıda.** R_ds(on)'un sıcaklıkla artışı ortalama katta yok (ayrıntılı MOSFET'te var: K ∝ T^−1,5). Eklenirse ESC'nin 25 K/W'lık ısıl direnciyle 20 A'de ısıl kaçak olur; o direnç ölçülmüş değil. Diyotun ters toparlanma yükü (Q_rr) yok.
