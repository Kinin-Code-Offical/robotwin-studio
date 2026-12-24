# PLC adresleri: süreç görüntüsü tek yer [plc-adres]

25 Aralık 2026. AT ile adrese bağlanan değişkenler ve programda doğrudan yazılan adresler.

## Sorun

Adresli her değişken değerini kendi kutusunda tutuyor, tarama başında görüntüden okuyup sonunda geri yazıyordu:

- `Hiz AT %MW3 : INT := 50` ilk taramada 0 oluyordu: boş görüntü ilk değerin üstüne okunuyordu.
- Soğuk başlatma belleği temizlemiyor, adresli değişken eski değerinde kalıyordu.
- Bir adresin iki adı aynı taramada birbirini görmüyor, tarama sonunda hangisi sonra yazılırsa o kalıyordu.
- `AT %MW0 : UINT` 32 767'nin üstünde eksi okunuyor, REAL ve DINT sessizce 16 bite kesiliyordu.
- Yalnız `%IX`, `%QX` ve `%MW` vardı; programın adını anmadığı bir sözcük panelde boş okunuyordu.

## Karar

1. **Değer görüntüdedir.** Adresli değişken görüntünün bitlerine açılan bir penceredir; iki ad aynı yeri aynı anda görür.
2. **Bitlerin anlamını değişkenin türü söyler**: UINT işaretsiz, REAL tek duyarlık, TIME 32 bitlik milisaniye.
3. **Adres boyları**: bit `%MX4.7` (`%M4.7` de olur), bayt `%MB3`, sözcük `%MW2`, iki sözcük `%MD1`, dört sözcük `%ML0`; girişlerde ve
   çıkışlarda da. Adres kendi boyunu sayar: `%MD1`, `%MW2` ile `%MW3`'tür; düşük sözcük önce gelir. Modbus'ta tutma yazmaçları `%MW`'lerdir.
4. **Adresinden geniş tür ardındaki sözcükleri de alır.** O sözcükte başka bir değişken duruyorsa derleme hatasıdır. Bilerek
   üst üste koymak için geniş olan kendi boyundaki adrese bağlanır (`%MD1`).
5. **İlk değer görüntüye yazılır**; soğuk başlatma önce belleği ve çıkışları temizler.
6. **Arızalanan tarama görüntüde iz bırakmaz**: çıkışlar ve bellek taramadan önceki gibi kalır.

## Ölçüt

`PlcAddressTests`: ilk değer, soğuk başlatma, tür türü okuma, iki ad, üst üste gelme, arıza, programın anmadığı adres.
