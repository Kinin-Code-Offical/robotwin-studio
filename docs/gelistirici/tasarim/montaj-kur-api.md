# Montajın API'den devreye göre kurulması

25 Aralık 2026. Uygulamanın Montaj sekmesinin yaptığını, yani projenin devresini, PCB'sini ve kodunu gerçek parçalardan bir
montaja çevirip onunla güncel tutmayı, API'ye açmanın tasarımı.

Çekirdek: `Sandbox/ProjectAssembly.cs` (hazır), `Automation/ApiSession.AssemblyBuild.cs` (yeni).

## Bugün

- Uygulamada Montaj açılınca devredeki her parça yerine konur, kablolar ağlara göre çekilir, tekerlekli bir projenin gövdesi
  kurulur; devre değişince montaj da değişir, elle konan yerler ve eklemler kalır.
- API'de `assembly.open` projede kayıtlı montajı açar, kayıtlı değilse boş bir dünya verir. Devreden montaj kurmanın yolu yok:
  bir ajan her parçayı ve her kabloyu tek tek eklemek zorunda, devre değişince de hepsini kendisi izlemeli.
- Montaja başka bir proje katmak ve onu çıkarmak yalnız pencereden.

## Karar

1. **`assembly.sync`** taslağın montajını projeleriyle güncel eder, montaj yoksa kurar. `form`, taslağın kendi projesinin
   nasıl girdiğini değiştirir: `auto`, `with_pcb` (PCB'si tek kart), `loose_parts` (her parça ayrı).
2. **`assembly.add`** başka bir `.rwproj`'u montaja yanına koyarak katar; **`assembly.remove`** bir projeyi kartı, parçaları ve
   kablolarıyla çıkarır. Çıkarılan proje kimliğiyle ya da başlığıyla söylenir.
3. **Yanıt** hepsinde aynı: ne eklendi, güncellendi, çıkarıldı, hangi parçanın adı değişti, hangisi neden ayrıldı, kablolar,
   uyarılar ve montajdaki projeler. `dry_run` hiçbir şeyi değiştirmeden aynı yanıtı verir.
4. **Dosyası bulunamayan proje** güncellenemez ama montajda kalır; yanıtta `found: false`. Çalışma klasörünün dışındaki dosya
   okunmaz, o da bulunamamış sayılır.
5. **Taslağa yazılır.** Dünya olarak açmak `assembly.open`'ın, .rwproj'a kaydetmek `circuit.save`'in işi olarak kalır.
   Oturumda açık duran montaj kendiliğinden değişmez; yeniden `assembly.open` gerekir.

## Sınırlar

- Parçalar kitaplıktaki ölçüleriyle dizilir; uygulama 3D modellerin sınırlarını da kullandığı için iki dizilim birkaç
  milimetre ayrılabilir.
- Eski dosyalardaki araç montajının (sensör ve motor yuvaları) alanları API'den değiştirilmez; `assembly.sync` onlardan
  gövdeyi kurar, sonrası `world.edit`'in işidir.

## Doğrulama

- Tekerlekli hazır projeden kurulan montaj uygulamanın kurduğuyla aynı nesneleri, eklemleri ve kabloları taşır.
- Devreye parça eklenip çıkarılınca `assembly.sync` yalnız onu ekler ve çıkarır; elle taşınan parça yerinde kalır.
- İkinci çağrı hiçbir şey değiştirmez; `dry_run` taslağı bayt bayt aynı bırakır.
- Eklenen proje çıkarılınca montaj eklenmeden önceki hâline döner.
