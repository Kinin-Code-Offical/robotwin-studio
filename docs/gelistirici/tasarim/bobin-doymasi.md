# Bobinin doyması

27.12.2026

## Bugün

- Bobinin doyma akımı (`isat`) hazır parçalarda yazılıdır ama yalnız arıza tespiti okur: tepe akım onu geçince `OVER_RATING` çıkar.
- Endüktans akımla azalmaz. Doyma akımının üç katında bile akım düz bir rampa çizer; anahtarı, diyodu ve besleyi zorlayan sivri tepe görünmez.

## Veri sayfaları

Radyal, ferrit makara çekirdekli bobinlerde endüktansı %10, %20 ve %30 azaltan akım (25 °C):

| Bobin | %10 | %20 | %30 |
|---|---|---|---|
| RFC0807B, 12 µH | 5,70 A | 6,30 A | 6,65 A |
| RFC0807B, 470 µH | 0,90 A | 1,0 A | 1,1 A |
| RFC0810B, 33 µH | 3,5 A | 4,0 A | 4,3 A |
| DR0608, 10 µH | 3,2 A | 3,6 A | 4,0 A |
| DR0608, 100 µH | 1,0 A | 1,2 A | 1,3 A |
| DR0608, 1 mH | 0,35 A | 0,40 A | 0,43 A |

Ortalama oranlar: %20 için 1,14, %30 için 1,23. Daha derini bir makalede ölçülmüştür (MSS7341, 10 µH; Electronics 2022, 11, 2472): %30 azalma 2,24 A'de, %70 azalma 3,07 A'de, derin doymada kalan 1 µH / 11,3 µH = 0,09.

## Karar

1. **Endüktans akıma göre türevdir**: `L(i) = dλ/di = L∞ + (L₀ − L∞) / (1 + (i/Iₖ)⁶)`, `L∞ = 0,09·L₀`. `Iₖ`, `isat` akımında endüktans tam %10 azalacak biçimde bulunur: `Iₖ = 1,417·isat`.
2. **Biçim yukarıdaki noktalarla sınandı**: altı bobinin %20 ve %30 akımlarını %8 içinde verir; %70/%30 akım oranı 1,376'dır, ölçülen 1,371.
3. **Dal denklemi akıyla yazılır** (`λ(i)`, kapalı biçimde): bir adımda ne kadar akı eklendiyse o kadar volt-saniye harcanmıştır, adım boyuna bağlı enerji doğmaz.
4. **`isat` 0 ise bobin doymaz**, bugünkü gibi doğrusaldır.
5. **AC çözümlemesi çalışma noktasındaki endüktansı görür**; saklanan enerji `∫ i dλ`'dır.
6. **Bağlı sargılarda** karşılıklı endüktans akımla azalmaz.

## Sınırlar

- Biçim ferrit makara çekirdeğinkidir. Demir tozu çekirdek daha erken ve daha yavaş doyar.
- %70'ten derin doyma tek bir bobinde ölçülmüş bir orana dayanır.
- Isınan ferrit daha erken doyar; model bunu bilmez. Çekirdek kaybı ve histerezis de yoktur.
- Hazır dönüştürücü modülleri (LM2596, MT3608) kendi bobinleriyle ortalama modelde çözülür, bu model onlara girmez.

## Doğrulama

`InductorSaturationTests`: veri sayfalarının noktaları; sabit gerilimde akımın bağımsız bir çözücüyle karşılaştırılması; adım boyunu değiştirince aynı akım; bir çevrimde enerji defteri; AC'de küçülen endüktans; `isat` 0 iken eski sonuçların bit bit aynısı.
