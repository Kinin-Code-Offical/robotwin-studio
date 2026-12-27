# Pile basılan enerji

*27.12.2026 · [pil-sarji]*

## Bugün

- Dolu bir pile ya da şarj edilemeyen bir pile akım basılınca doluluk değişmez, ama gelen güç hiçbir yere yazılmaz. Pil yalnız iç direnci ve polarizasyonu kadar ısınır, kalanı yok olur: 12 V'luk darbelerle beslenen bir AA'da yarım saniyede verilen 125 J'ün 20 J'ü hiçbir hesapta yoktur.
- Kimyasal hesap açık devre gerilimiyle sayılır, pilin kalan enerjisi ise doluluk eğrisinin altındaki alandır. İkisi tam olarak aynı şey değildir: soğuk bir pilde açık devre gerilimi, soğuğun tuttuğu pay kadar aşağıdadır.
- Devre taslağında pilin kendi sıcaklığı yalnız I²·R ile artar, polarizasyonunun ısısı eksiktir. Dünyada bu ısı vardır.
- Yanan bir pilin içindeki enerji kimyasal hesaptan iz bırakmadan silinir.
- Arıza tespiti bunların hiçbirini söylemez; şarj akımını da "deşarj akımı" diye yargılar.

## Kaynaklar

- NiMH (Energizer, Nickel Metal Hydride Handbook): aşırı şarjda gelen enerjinin büyük bölümü ısıya döner ve pil hızla ısınır. Damla şarj kapasitenin kırkta birinin altında tutulur; bir saatten kısa şarj yalnız gerektiğinde yapılır.
- Alkalin (Duracell N9100): birincil pildir; şarj edilmeye çalışılınca gaz çıkarır ve patlayabilir.
- Lityum iyon (LG INR18650 MJ1): 4,2 ± 0,05 V'a kadar, en çok 1C ile şarj edilir; akım 50 mA'e inince şarj biter.

## Karar

1. Pil, alabildiği kadar yük alır: şarj edilebilen dolana kadar, birincil pil hiç. Alamadığı yükün gücü kendi ısısıdır.
2. Bir adımın enerjisini pil kendisi sayar, çünkü adımın içinde dolabilir ya da boşalabilir: kimyasının verdiği, saklanan yük × doluluğunun gerilimi; uçlarının aldığı, defterin kuralıyla (iki ucun ortalaması ya da geri Euler'de sonu) V·I. İkisinin farkı ısıdır. Soğuğun tuttuğu gerilim payı da böylece ısı sayılır.
3. Polarizasyon bir sığa ile yanındaki dirençtir: ½·(τ/R_p)·V_p² tutar ve bunu yük kalktıktan sonra zaman sabitiyle ısı olarak bırakır. Akım çarpı polarizasyon gerilimini hemen ısı saymak, kısa darbelerde ısıyı yanlış yere koyar.
4. Devre taslağı, araç ve dünya aynı ısıyı kullanır.
5. Kalan enerji, doluluk eğrisinin altındaki alandır ve eğrinin kendi noktalarıyla tam hesaplanır.
6. Yanan pilin kalan enerjisi odaya yazılır ("yanan hücre").
7. Arıza tespiti:
   - `BATTERY_CHARGED`: şarj edilemeyen pile akım basılıyor (hata).
   - `BATTERY_OVERCHARGED`: dolu pil hâlâ şarj ediliyor (lityumda hata, ötekilerde uyarı).
   - `OVER_RATING`, "Şarj akımı": lityum iyon, LiFePO4 ve NiMH'de 1C, kurşun–asitte 0,4C. Deşarj akımı artık yalnız pilden çıkan akımdır.
   - Bu ikisi, koşunun ortalamasında kapasitenin binde birini (birincil), yüzde birini (lityum, kurşun–asit) ya da yirmide birini (NiMH) geçince söylenir; bir diyodun kaçağı ve damla şarj söylenmez. Alınamayan yük pilin verdiğinin onda birinden azsa da söylenmez: frenleyen motorun geri verdiği darbeler şarj değildir.
   - Böyle yanan pilin açıklaması ve önerisi de şarjı anlatır, yükü değil.

## Sınırlar

- NiMH pil gerçekte dolmaya yaklaşırken yavaş yavaş daha az yük alır; modelde eksiksiz alır ve dolunca birden keser. Dolunca görülen küçük gerilim düşüşü (−ΔV) de yoktur.
- Aşırı şarj edilen lityum pilin gerilimi 4,2 V'un üstüne çıkmaz; yalnız ısınır.
- Şarj edilen birincil pilin gazı ve sızıntısı yalnız bulgunun metnindedir.
- Termal kaçağa giren hücrenin enerjisi odaya yazılır; hücreyi ve yanındakileri ısıtmaz.

## Doğrulama

- Sekiz kimya ve doluluk: pile giren enerji, sakladığı ile ısısının toplamıdır (binde beş içinde); dolu ve birincil pilde saklanan sıfırdır, sıcaklık artışı ısının ısı sığasına bölümüne uyar.
- Dolu sınırının iki yanında saniyede bin kez dolup boşalan ve soğukta payı tutulan pillerde kimyanın verdiği ile kalan enerjinin farkı aynıdır (on binde bir içinde).
- Dünyada, 12 V'luk darbelerle beslenen 16 hazır pilin hepsinde kimyasal hesap kapanır: açık en çok 1 mJ (önce yarım saniyede 20 J'e kadar). Yanan pilde de kapanır.
- Darbenin fizik adımına göre yeri pilin ısısını değiştirmez.
