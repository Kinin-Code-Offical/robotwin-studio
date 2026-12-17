using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    /// <summary>
    /// [esp32fast] FastLED in the fast mode. Its ESP32 layer drives the chip's RMT and registers through 32-bit pointers and
    /// does not build for the PC; FastLED has its own platform for running on a PC (its "stub", which its makers build their
    /// tests with), and the fast mode builds FastLED on that one, from a copy of the library: every ESP32 branch gives way to
    /// the stub when <see cref="Define"/> is set, the stub's system layer is the simulation's own (pins, millis, delay of the
    /// ESP32 HAL, instead of its own copies with other signatures and pin numbers), and its LED controller, which sends
    /// nothing on a PC, sends each frame through the RMT as the real ESP32 driver does: the bytes reach the strip wired to the
    /// pin like Adafruit_NeoPixel's. Colour order, brightness, colour correction and dithering are FastLED's own.
    /// </summary>
    internal static class Esp32FastLedOverlay
    {
        /// <summary>Set for the whole build (sketch and libraries) when FastLED is in it.</summary>
        public const string Define = "FASTLED_STUB_IMPL";

        /// <summary>The copies made (their root → the library's own folder), so a build error reported in one is the original's.</summary>
        private static readonly ConcurrentDictionary<string, string> Copies = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>A path inside one of the copies, as the library's own; null when it is in none.</summary>
        internal static string? OriginalOf(string path)
        {
            foreach (var kv in Copies)
                if (path.StartsWith(kv.Key, StringComparison.OrdinalIgnoreCase))
                    return kv.Value + path.Substring(kv.Key.Length);
            return null;
        }

        /// <summary>
        /// FastLED (when the sketch uses it) is built from a copy under <paramref name="root"/>; its include folders and
        /// sources point there. When the variable-length-array rewrite has already copied it, that copy is changed in
        /// place. Returns the header every unit of the build starts with (null: FastLED is not in it): FastLED's own sources
        /// read GCC's attributes before any of its headers brings the HAL's Arduino.h, which maps them for MSVC.
        /// </summary>
        public static string? Apply(IList<ResolvedLibrary> libraries, string root, StringBuilder log, Esp32VlaRewrite? vla)
        {
            bool any = false;
            foreach (var lib in libraries)
            {
                string folder = Path.GetFullPath(lib.Folder).TrimEnd('\\', '/');
                string src = Path.Combine(folder, "src");
                if (!File.Exists(Path.Combine(src, "FastLED.h")) && !File.Exists(Path.Combine(folder, "FastLED.h"))) continue;
                if (LibraryVersion(folder) is { } v && v >= new Version(3, 10))
                {
                    // 3.10 brought its own standard library written for GCC and clang (their atomics, its own integer
                    // types): it does not build with MSVC, and the sketch runs its real-chip build on the emulator instead
                    log.AppendLine("FastLED " + v + ": hızlı modda derlenmiyor (GCC'ye yazılmış kendi standart kütüphanesi); donanım uyumlu modda çalışır");
                    continue;
                }

                if (vla?.CopyOf(folder) is { } made)
                {
                    int changed = 0;
                    foreach (string file in Directory.GetFiles(made, "*", SearchOption.AllDirectories))
                    {
                        string text = File.ReadAllText(file), next = Replacement(file.Substring(made.Length)) ?? Gate(text);
                        if (next == text) continue;
                        File.WriteAllText(file, next, new UTF8Encoding(false));
                        changed++;
                    }

                    log.AppendLine("FastLED: kopyasında " + changed.ToString(System.Globalization.CultureInfo.InvariantCulture) + " dosya bilgisayar platformuna (stub) ve simülasyonun RMT'sine çevrildi");
                    any = true;
                    continue;
                }

                string copy = Path.Combine(root, Path.GetFileName(folder));
                Copies[copy] = folder;
                int files = 0;
                foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                {
                    string rel = file.Substring(folder.Length);
                    if (rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(p => p.StartsWith(".", StringComparison.Ordinal))) continue;
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    if (ext != ".h" && ext != ".hpp" && ext != ".c" && ext != ".cpp" && ext != ".inc" && ext != ".ipp" && ext != ".tpp") continue;
                    string target = copy + rel;
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.WriteAllText(target, Replacement(rel) ?? Gate(File.ReadAllText(file)), new UTF8Encoding(false));
                    files++;
                }

                string Map(string p)
                {
                    string full = Path.GetFullPath(p);
                    return full.StartsWith(folder, StringComparison.OrdinalIgnoreCase) ? copy + full.Substring(folder.Length) : p;
                }

                var includes = lib.IncludeDirs.Select(Map).ToList();
                var sources = lib.Sources.Select(Map).ToList();
                lib.IncludeDirs.Clear();
                lib.IncludeDirs.AddRange(includes);
                lib.Sources.Clear();
                lib.Sources.AddRange(sources);
                log.AppendLine("FastLED: " + files.ToString(System.Globalization.CultureInfo.InvariantCulture) + " dosya, bilgisayar platformuyla (stub) ve simülasyonun RMT'siyle derleniyor");
                any = true;
            }

            if (!any) return null;
            Directory.CreateDirectory(root);
            string prelude = Path.Combine(root, "rw_fastled_prelude.h");
            File.WriteAllText(prelude, Prelude, new UTF8Encoding(false));
            return prelude;
        }

        private const string Prelude = @"// [esp32fast] First in every unit of a build with FastLED (RobotWin Studio): C++ starts with the HAL's Arduino.h, as an
// Arduino build does (it maps GCC's attributes and built-ins for MSVC); C only needs the attributes.
#ifdef __cplusplus
#include <Arduino.h>
#elif defined(_MSC_VER) && !defined(__attribute__)
#define __attribute__(x)
#endif
#if !defined(_MSC_VER) && !defined(__nop)
#define __nop() __asm__ __volatile__(""nop"")
#endif
";

        /// <summary>The library's version from its library.properties, or null.</summary>
        internal static Version? LibraryVersion(string folder)
        {
            string props = Path.Combine(folder, "library.properties");
            if (!File.Exists(props)) return null;
            foreach (string line in File.ReadAllLines(props))
                if (line.StartsWith("version=", StringComparison.Ordinal))
                {
                    var m = Regex.Match(line.Substring(8), @"^\s*(\d+)\.(\d+)(?:\.(\d+))?");
                    if (m.Success)
                        return new Version(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0);
                }

            return null;
        }

        private static readonly string[] Gated = { "ESP32", "ARDUINO_ARCH_ESP32", "ESP_PLATFORM" };

        /// <summary>Every test of the ESP32's own defines also asks that FastLED is not on its PC platform.</summary>
        internal static string Gate(string text)
        {
            foreach (string name in Gated)
            {
                string off = "(defined(" + name + ") && !defined(" + Define + "))";
                text = Regex.Replace(text, @"#(\s*)ifdef\s+" + name + @"\b", "#$1if " + off);
                text = Regex.Replace(text, @"#(\s*)ifndef\s+" + name + @"\b", "#$1if !" + off);
                text = Regex.Replace(text, @"\bdefined\s*\(\s*" + name + @"\s*\)", off);
                text = Regex.Replace(text, @"\bdefined\s+" + name + @"\b", off);
            }

            // GCC's inline assembly does not build with MSVC for x64: the no-op delays of the generic (non-AVR) branch are
            // its intrinsic instead
            text = Regex.Replace(text, @"__asm__\s+__volatile__\s*\(\s*""nop\\n""\s*\);", "__nop();");
            text = Regex.Replace(text, @"__asm__\s+__volatile__\s*\(\s*""nop\\n\\t nop\\n""\s*\);", "__nop(); __nop();");
            // MSVC has no variable-length arrays either: FastLED's own emulation for clang (alloca) serves it too
            text = Regex.Replace(text, @"#if\s+!VARIABLE_LENGTH_ARRAY_NEEDS_EMULATION\b",
                "#if defined(_MSC_VER)\n#undef VARIABLE_LENGTH_ARRAY_NEEDS_EMULATION\n#define VARIABLE_LENGTH_ARRAY_NEEDS_EMULATION 1\n#include <malloc.h>\n#endif\n#if !VARIABLE_LENGTH_ARRAY_NEEDS_EMULATION");
            // a hint that a variable is used there (an empty assembly block with it as input): a plain use of it
            text = Regex.Replace(text, @"#define\s+FORCE_REFERENCE\(var\)\s+asm\s+volatile\s*\([^\n]*\)", "#define FORCE_REFERENCE(var) ((void)(var))");
            // GCC's weak definitions are plain ones under MSVC: FastLED's stand-ins for a bare PC would replace the HAL's
            // yield and the C runtime's atexit (the sketch's static objects never destroyed): left out
            text = Regex.Replace(text, @"(?m)^[ \t]*extern\s+""C""\s+__attribute__\s*\(\(\s*weak\s*\)\)\s+int\s+atexit\s*\(.*$", "// [esp32fast] atexit is the C runtime's");
            text = Regex.Replace(text, @"#if\s+FASTLED_DEFINE_WEAK_YEILD_FUNCTION\b", "#if 0 // [esp32fast] yield is the HAL's");
            return text;
        }

        /// <summary>The stub's files the fast mode has its own of (relative path, either separator), or null.</summary>
        private static string? Replacement(string rel)
        {
            string r = rel.Replace('\\', '/').TrimStart('/');
            if (r.EndsWith("platforms/stub/led_sysdefs_stub_generic.h", StringComparison.OrdinalIgnoreCase)) return SysDefs;
            if (r.EndsWith("platforms/stub/led_sysdefs_stub.cpp", StringComparison.OrdinalIgnoreCase)) return "// [esp32fast] millis, micros, delay and pinMode come from the simulation's ESP32 HAL.\n";
            if (r.EndsWith("platforms/stub/clockless_stub_generic.h", StringComparison.OrdinalIgnoreCase)) return Clockless;
            return null;
        }

        private const string SysDefs = @"// [esp32fast] FastLED's PC platform on the simulation's ESP32 HAL (RobotWin Studio): the pins, clock and delays are the
// simulated chip's, not the stub's own (which numbered INPUT and OUTPUT 0 and 1 and timed with the PC's clock).
#ifndef __INC_LED_SYSDEFS_STUB_H
#define __INC_LED_SYSDEFS_STUB_H

#ifndef FASTLED_STUB_IMPL
#define FASTLED_STUB_IMPL
#endif

#include <stdint.h>
#include <Arduino.h>

#ifndef F_CPU
#define F_CPU 240000000
#endif

#ifndef FASTLED_HAS_MILLIS
#define FASTLED_HAS_MILLIS 1
#endif

#define FASTLED_USE_PROGMEM 0
#define FASTLED_ALLOW_INTERRUPTS 1
#define INTERRUPT_THRESHOLD 0

#ifndef digitalPinToBitMask
#define digitalPinToBitMask(P) ( 0 )
#endif
#ifndef digitalPinToPort
#define digitalPinToPort(P) ( 0 )
#endif
#ifndef portOutputRegister
#define portOutputRegister(P) ( 0 )
#endif
#ifndef portInputRegister
#define portInputRegister(P) ( 0 )
#endif

typedef volatile uint32_t RoReg;
typedef volatile uint32_t RwReg;

#endif // __INC_LED_SYSDEFS_STUB_H
";

        private const string Clockless = @"// [esp32fast] The clockless LED controller of FastLED's PC platform, sending each frame through the simulation's RMT as
// the ESP32 driver does (RobotWin Studio): a 1 bit 0.8 us high, a 0 bit 0.4 us high, at the RMT's 10 MHz; the strip wired
// to the pin decodes it like a WS2812.
#pragma once

#include ""fl/namespace.h""
#include ""eorder.h""
#include ""fl/unused.h""
#include <stdlib.h>
#include <esp32-hal.h>

FASTLED_NAMESPACE_BEGIN

#define FASTLED_HAS_CLOCKLESS 1

template <int DATA_PIN, int T1, int T2, int T3, EOrder RGB_ORDER = RGB, int XTRA0 = 0, bool FLIP = false, int WAIT_TIME = 0>
class ClocklessController : public CPixelLEDController<RGB_ORDER> {
    bool mReady = false;
    rmt_data_t* mItems = nullptr;
    size_t mCapacity = 0;

public:
    virtual void init() { }

protected:
    virtual void showPixels(PixelController<RGB_ORDER> & pixels) {
        if (!mReady) {
            mReady = rmtInit(DATA_PIN, RMT_TX_MODE, RMT_MEM_NUM_BLOCKS_1, 10000000);
            if (!mReady) return;
        }
        size_t need = (size_t)pixels.size() * 24;
        if (need == 0) return;
        if (need > mCapacity) {
            rmt_data_t* grown = (rmt_data_t*)realloc(mItems, need * sizeof(rmt_data_t));
            if (!grown) return;
            mItems = grown;
            mCapacity = need;
        }
        size_t k = 0;
        while (pixels.has(1) && k + 24 <= mCapacity) {
            uint8_t bytes[3] = { pixels.loadAndScale0(), pixels.loadAndScale1(), pixels.loadAndScale2() };
            for (int i = 0; i < 3; i++)
                for (int b = 7; b >= 0; b--, k++) {
                    bool one = (bytes[i] >> b) & 1;
                    mItems[k].val = 0;
                    mItems[k].level0 = 1;
                    mItems[k].duration0 = one ? 8 : 4;
                    mItems[k].level1 = 0;
                    mItems[k].duration1 = one ? 4 : 8;
                }
            pixels.advanceData();
            pixels.stepDithering();
        }
        rmtWrite(DATA_PIN, mItems, k, RMT_WAIT_FOR_EVER);
    }
};

FASTLED_NAMESPACE_END
";
    }
}
