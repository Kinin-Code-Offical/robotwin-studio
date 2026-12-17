# ESP32 hızlı modu Linux'ta

Yol haritası maddesi: `esp32-linux`. Kapsam: ESP32 (ve aynı HAL'i kullanan Pico, STM32) çizimlerinin Linux'taki başsız
pakette yazılımıyla koşması; dünya FMU'sunun linux64 ikilisi; betik ve FMU süreçlerinin Linux'taki bellek sınırı.

## Bugünkü yol (Windows)

Çizim ve Arduino HAL'i MSVC ile bir DLL'e derlenir. DLL'i küçük bir program (`rw_sketch_host.exe`) kendi sürecinde yükler;
uygulamayla tek bir paylaşılan bellek bölgesi ve iki olay nesnesi üzerinden konuşur. Görevler gerçek iş parçacıklarıdır, ama
aynı anda yalnız biri koşar.

## Linux'ta seçilen yol

**Çizim başına tek bir 32 bit, statik program.** Çizim, HAL ve çizim süreci `g++ -m32 -static` ile tek dosyaya bağlanır.
`.so` ve `dlopen` yoktur.

| Soru | Seçim | Neden |
|---|---|---|
| Sözcük boyu | 32 bit (`-m32`) | 64 bit Linux'ta `long` 64 bittir; ESP32'de ve Windows'ta 32. `unsigned long` taşması, `sizeof(long)`, `%ld` ve `int` / `long` aşırı yüklemeleri yalnız 32 bitte yongadaki gibi çalışır. İşaretçi ve `size_t` de yongadaki boyda olur. |
| Kayan nokta | `-msse2 -mfpmath=sse -ffp-contract=off` | x87'nin 80 bitlik ara değerleri sonucu değiştirir; SSE2, Windows derlemesiyle aynı yuvarlar. |
| `char` | İşaretsiz (`-funsigned-char`, Windows'ta `/J`) | Xtensa, RISC-V ve ARM GCC'sinde `char` işaretsizdir; x86'da işaretli olunca 200 baytı -56 okunur ve `c > 127` öbür dala gider. |
| Yükleme | Statik program | Çalışma anında 32 bit kitaplık aranmaz. `operator new` gibi simgeler başka bir kitaplığınkine bağlanamaz. |
| Aynı çizimin iki kartı | İki süreç | Her sürecin kendi belleği vardır; dosyanın kopyası gerekmez. |
| Aynı süreçte koşma | Yok | 32 bit program 64 bit sürece yüklenmez. Linux'ta çizim hep kendi sürecindedir. |

Gerek: x64 Linux ve `g++-multilib` (Debian, Ubuntu). Derleyici ya da 32 bit kitaplıkları yoksa kart yazılımsız koşar; olay,
eksik olanı ve kurulacak paketi söyler. ARM64 Linux desteklenmez; olay bunu da söyler.

## Süreçler arası konuşma

Bölgenin düzeni aynıdır (`Packet`, `Record`, veri alanları); alanlar doğal hizada olduğu için 32 ve 64 bitte aynı yere düşer.

- **Bellek:** uygulama `/dev/shm` altında yalnız kendisinin okuyabildiği bir dosya açar, ikisi de eşler; çizim süreci hazır
  olduğunu söyleyince dosya silinir.
- **Olaylar:** bölgenin başındaki iki 32 bitlik sözcük ve `futex`. `sem_t` kullanılmaz: 32 ve 64 bitte düzeni farklıdır.
  Windows'taki gibi önce 50 µs yoklanır, sonra uyunur.
- **Çıkış:** uygulama beklerken sürecin yaşayıp yaşamadığına da bakar. Çizim süreci de beklerken ebeveyninin değiştiğini
  görürse kapanır; `PR_SET_PDEATHSIG` kullanılmaz, çünkü süreci başlatan iş parçacığı bitince de tetiklenir.

## Yalıtım

Çizim süreci, çizimin ilk satırından önce kendini kısıtlar:

- `RLIMIT_AS` 1 GB, `RLIMIT_CORE` 0;
- `PR_SET_NO_NEW_PRIVS` ve bir `seccomp` süzgeci: yalnız bellek, iş parçacığı, saat, işaret ve `futex` çağrıları geçer.
  Dosya açma, ağ ve yeni süreç `EPERM` alır; `clone3` `ENOSYS` alır, glibc `clone`'a döner.

Süzgeç kurulursa düzey `Sandbox`, kurulamazsa `Process` olur; Windows'taki anlamlarıyla aynıdır.

## Zamanlayıcının taşınması

`rw_runtime.cpp` Win32 çağrılarını doğrudan yapmaz; `rw_os.h`'deki küçük katmanı kullanır.

| İş | Windows | Linux |
|---|---|---|
| Kilit, bekleme | `CRITICAL_SECTION`, `CONDITION_VARIABLE` | özyinelemeli `pthread_mutex_t`, `pthread_cond_t` (tekdüze saat) |
| Görev | `_beginthreadex`, 1 MB | `pthread_create`, 1 MB |
| Çökme | `__try` / `__except` | `SIGSEGV`, `SIGBUS`, `SIGFPE`, `SIGILL`; ayrı işaret yığını, `siglongjmp` |
| Dönmeyen görev | `SuspendThread` ve bağlamı değiştirme | göreve işaret; API'nin ya da yığının içinde değilse `siglongjmp` |
| Yonganın belleği | `HeapCreate` ve `HeapSize` | `malloc` önünde istenen boyu tutan başlık: `ESP.getFreeHeap()` aynı sayar |

Hata yazıları aynıdır (`LoadProhibited`, `StoreProhibited`, `IntegerDivideByZero` ...).

## FMU ve betikler

- `world.export_fmu`: linux64 ikilisi NativeAOT ile Linux'ta derlenir; pakette varsa `binaries/linux64` (FMI 2) ve
  `binaries/x86_64-linux` (FMI 3) altına konur.
- Betik süreci Linux'ta `RLIMIT_AS` ile başlayamaz: .NET çalışma zamanı büyük adres aralığı ayırır. Sınır iki katlıdır
  (`LinuxMemoryHold`): .NET yığını sınırın %80'inde durur (`DOTNET_GCHeapHardLimit`), betik `OutOfMemoryException` alır;
  sürecin kendi belleği (`/proc/<pid>/statm`) 50 ms'de bir okunur, sınırı geçen süreç durdurulur ve olay bunu söyler.
- FMU süreci aynı sınırı kullanır, ama içe alınan FMU'ların yalnız Windows ikilisi yüklenir (`Fmu2Instance`, `Fmu3Instance`);
  Linux ikililerinin yüklenmesi bu maddenin dışındadır.

## Bitti sayılması için

Linux CI işinde bir ESP32 örnek dünyası yazılımıyla koşar; seri çıktısı ve pin değişimlerinin zamanları Windows'ta kaydedilmiş
olanla aynıdır. Kayıt depoda durur, iki işletim sisteminin testi de onunla karşılaştırır.

Aynı olması beklenmeyenler: `sin`, `pow` gibi C kitaplığı işlevlerinin son basamağı ve standart kitaplık kaplarının
(`std::vector`, `std::string`) yığında tuttuğu yer.

## Sıra

1. `rw_os.h` ve zamanlayıcı, MSVC'ye özgü adların karşılıkları. Windows'ta davranış değişmez.
2. Derleyici: `g++` ya da `clang++` bulma, bayraklar, iletilerin okunması.
3. Çizim süreci ve uygulama tarafı.
4. Linux CI işi, altın kayıt.
5. FMU ikilisi ve bellek sınırları.
