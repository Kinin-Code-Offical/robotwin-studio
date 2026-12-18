# STEP, IGES ve BREP'in Linux'ta okunması (`step-okuma`)

Yol haritasındaki adı `step-okuma` (0.16, P2). Bu belge yolu ve ölçütleri verir; iş bu belgeye göre yapılır.

## Bugün

- Okuma Open CASCADE (OCCT 8.0.2) köprüsüyle yapılıyor: `CoreSim/native/occt/rw_occt.cpp`, `RobotWin.Occt.dll` ve OCCT
  araç takımlarının DLL'leri (`third_party/occt/win-x64`, `win-arm64`; 42 MB, 31 dosya). Köprü dosyayı okur, yüzleri ağlar,
  montajın yerleşimlerini ve renklerini verir. Modelleme, fizik ve çizim motorun kendisinde kalır.
- Yükleme yalnız Windows'ta: `OcctBridge.cs` köprüyü `LoadLibraryExW` ile açıyor. Linux'ta `Available` yanlış; başsız Linux
  paketi `model.import` ile CAD dosyası alamıyor.
- Yazma her yerde çalışıyor: STEP'i motorun kendi yazıcısı yazıyor (`StepWriter`, `StepSurfaces`).

## Karar: köprünün Linux derlemesi

Motorun kendi okuyucusu (düzlem, silindir, koni, küre, torus, B-spline yüzeyleri; kırpma eğrileri; dikiş; üçgenleme) OCCT'nin
zaten yaptığını yeniden yazmak olur ve sağlamlığı yıllar ister: gerçek dosyalarda bozuk kenarlar, açık kabuklar, birim ve
tolerans farkları olağan. Okuma, motorun hesap yaptığı bir yer değil, bir dosya biçimi; o yüzden kütüphane kalır. Windows'ta
kullanılan sürüm ve seçeneklerle Linux'ta da derlenir; iki platform aynı dosyadan aynı ağı verir.

## Adımlar

1. **Köprü kaynağı taşınabilir.** `rw_occt.cpp` yalnız yol dönüşümü için `windows.h` kullanıyor (`WideCharToMultiByte`).
   .NET geniş dizgileri her platformda UTF-16 geçirir: işlevler yolu Windows'ta `wchar_t`, Linux'ta `char16_t` olarak alır,
   ikili arayüz aynı kalır ve depodaki Windows derlemesi yeniden derlenmeden çalışmayı sürdürür. Dışa açma makrosu
   Windows'ta `__declspec(dllexport)`, Linux'ta `__attribute__((visibility("default")))`.
2. **Yükleyici iki platformda.** `OcctBridge` Windows'ta bugünkü gibi; Linux'ta `NativeLibrary.Load` ile
   `libRobotWin.Occt.so`. Köprü ve OCCT kitaplıkları aynı klasörde, köprü `RPATH=$ORIGIN` ile bağlanır; ortam değişkeni
   gerekmez.
3. **CI'da derleme.** Yeni bir iş akışı (occt-linux, `occt-arm64.yml`'nin yanında): `ubuntu-22.04` (x64) ve `ubuntu-22.04-arm` (arm64). OCCT
   `V8_0_2` kaynağı, `build_occt.bat` ile aynı CMake seçenekleri (Draw, Tk, Tcl, OpenGL, FreeType, TBB, VTK, FreeImage,
   FFmpeg kapalı), aynı Ninja hedefleri (`TKDESTEP TKDEIGES TKMesh TKRWMesh`), köprü g++ ile. glibc 2.35'e bağlı kalır;
   daha eski dağıtımlar için ayrı derleme yok. Çıktı artefakt olarak yüklenir; `third_party/occt/linux-x64` klasörüne commit
   ile girer (Windows derlemeleri gibi). arm64 derlemesi de yapılır ama Linux arm64 paketi çıkana kadar depoya girmez.
4. **Paket.** Linux başsız paketi (`release.yml`, `RobotWin-Headless-<v>-linux-x64.tar.gz`) `occt` klasörünü taşır;
   `THIRD_PARTY_NOTICES.md`'deki OCCT bildirimi (LGPL 2.1 ve istisnası) Linux için de geçerli, kitaplıklar paylaşılan
   kitaplık olarak kalır.
5. **Testler Linux'ta.** `OcctBridgeTests` ve `RealStepTests` Linux CI işinde de koşar (köprü yoksa bugün olduğu gibi atlanır
   ve bunu yazar).

## Ölçütler

- Aynı STEP, IGES ve BREP dosyaları Windows ve Linux'ta üçgen sayısı %1, hacim ve yüzey alanı %0,1 içinde, montaj
  yerleşimleri ve renkleri aynı verir (`RealStepTests`'in dosyaları ve motorun kendi yazdığı STEP'ler).
- Motorun yazdığı STEP Linux'ta okunup yeniden yazılınca hacim %0,1 içinde (gidiş dönüş).
- `model.import` başsız Linux paketinde bir STEP montajını alır; bir dosya bozuksa hatayı adıyla söyler, süreç düşmez.
- Linux paketi köprüyle açılmış hâlde 65 MB, indirilen (tar.gz) hâlde 24 MB büyür (ölçülen; Windows'taki 42 / 17 MB: GCC'nin
  konumdan bağımsız kodu daha büyük, kitaplıklar ayıklanmış).

## Kapsam dışı

- macOS derlemesi (başsız paket macOS'a çıkmıyor).
- Dişlerin STEP'te eğri yüzeyle yazılması: ayrı madde (`step-dis`).
