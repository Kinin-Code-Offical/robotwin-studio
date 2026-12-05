using System.Collections.Generic;

namespace RobotWin.Studio.Firmware
{
    /// <summary>
    /// [d8-2] Compute-heavy ESP32 sketches for <c>--esp32-compare</c>: the kinds of work real projects do (a checksum over a
    /// buffer, a float FFT, an integer matrix product, a sort, text formatting, a float control loop), each printing its
    /// result's checksum and the microseconds its own <c>micros()</c> saw it take, so the two modes are set side by side on
    /// what they compute, how much simulated time it takes and how fast they run.
    /// </summary>
    internal static class Esp32Workloads
    {
        /// <summary>Each workload: its id, and the C++ body of <c>uint32_t work()</c> (with what it needs above it).</summary>
        public static readonly IReadOnlyList<(string Id, string Body)> All = new[]
        {
            ("crc32", @"
static uint8_t buf[16384];
uint32_t work() {
  uint32_t x = 12345;
  for (int i = 0; i < (int)sizeof(buf); i++) { x = x * 1103515245u + 12345u; buf[i] = (uint8_t)(x >> 16); }
  uint32_t crc = 0xFFFFFFFFu;
  for (int i = 0; i < (int)sizeof(buf); i++) {
    crc ^= buf[i];
    for (int k = 0; k < 8; k++) crc = (crc >> 1) ^ (0xEDB88320u & (0u - (crc & 1u)));
  }
  return ~crc;
}"),
            ("fft-256", @"
#include <math.h>
static float re[256], im[256];
uint32_t work() {
  const int n = 256;
  for (int i = 0; i < n; i++) { re[i] = sinf(2.0f * 3.14159265f * 5.0f * i / n) + 0.5f * sinf(2.0f * 3.14159265f * 40.0f * i / n); im[i] = 0.0f; }
  for (int i = 1, j = 0; i < n; i++) {
    int bit = n >> 1;
    for (; j & bit; bit >>= 1) j ^= bit;
    j ^= bit;
    if (i < j) { float t = re[i]; re[i] = re[j]; re[j] = t; t = im[i]; im[i] = im[j]; im[j] = t; }
  }
  for (int len = 2; len <= n; len <<= 1) {
    float ang = -2.0f * 3.14159265f / len, wr = cosf(ang), wi = sinf(ang);
    for (int i = 0; i < n; i += len) {
      float cr = 1.0f, ci = 0.0f;
      for (int k = 0; k < len / 2; k++) {
        float ur = re[i + k], ui = im[i + k];
        float vr = re[i + k + len / 2] * cr - im[i + k + len / 2] * ci, vi = re[i + k + len / 2] * ci + im[i + k + len / 2] * cr;
        re[i + k] = ur + vr; im[i + k] = ui + vi; re[i + k + len / 2] = ur - vr; im[i + k + len / 2] = ui - vi;
        float nr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = nr;
      }
    }
  }
  uint32_t sum = 0;
  for (int i = 0; i < n / 2; i++) sum += (uint32_t)lroundf(sqrtf(re[i] * re[i] + im[i] * im[i]));
  return sum;
}"),
            ("matris-32", @"
static int32_t a[32][32], b[32][32], c[32][32];
uint32_t work() {
  for (int i = 0; i < 32; i++) for (int j = 0; j < 32; j++) { a[i][j] = (i * 7 + j * 3) % 17 - 8; b[i][j] = (i * 5 + j * 11) % 13 - 6; }
  for (int i = 0; i < 32; i++) for (int j = 0; j < 32; j++) { int32_t s = 0; for (int k = 0; k < 32; k++) s += a[i][k] * b[k][j]; c[i][j] = s; }
  uint32_t h = 2166136261u;
  for (int i = 0; i < 32; i++) for (int j = 0; j < 32; j++) h = (h ^ (uint32_t)c[i][j]) * 16777619u;
  return h;
}"),
            ("siralama-2000", @"
#include <stdlib.h>
static uint32_t v[2000];
static int cmp(const void* x, const void* y) { uint32_t p = *(const uint32_t*)x, q = *(const uint32_t*)y; return p < q ? -1 : p > q; }
uint32_t work() {
  uint32_t x = 777;
  for (int i = 0; i < 2000; i++) { x ^= x << 13; x ^= x >> 17; x ^= x << 5; v[i] = x; }
  qsort(v, 2000, sizeof(v[0]), cmp);
  uint32_t h = 0;
  for (int i = 0; i < 2000; i += 37) h = h * 31u + v[i];
  return h;
}"),
            ("metin", @"
uint32_t work() {
  char line[64];
  String all;
  uint32_t h = 2166136261u;
  for (int i = 0; i < 200; i++) {
    snprintf(line, sizeof(line), ""T%03d=%.2f;"", i, i * 0.37f);
    all += line;
    if (all.length() > 512) { for (unsigned k = 0; k < all.length(); k++) h = (h ^ (uint8_t)all[k]) * 16777619u; all = """"; }
  }
  for (unsigned k = 0; k < all.length(); k++) h = (h ^ (uint8_t)all[k]) * 16777619u;
  return h;
}"),
            ("pid-trig", @"
#include <math.h>
uint32_t work() {
  float y = 0.0f, integ = 0.0f, prev = 0.0f, dt = 0.001f;
  for (int i = 0; i < 4000; i++) {
    float target = sinf(i * 0.01f) * 50.0f + cosf(i * 0.003f) * 20.0f;
    float e = target - y;
    integ += e * dt;
    float u = 2.0f * e + 0.5f * integ + 0.05f * (e - prev) / dt;
    prev = e;
    y += (u - 0.2f * y) * dt * 10.0f;
  }
  return (uint32_t)lroundf(y * 1000.0f);
}"),
        };

        /// <summary>The whole sketch of a workload: it runs over and over, printing its checksum and its time on the chip.</summary>
        public static string Sketch(string id, string body) => "// RobotWin --esp32-compare iş yükü: " + id + "\n#include <Arduino.h>\n" + body + @"

void setup() {
  Serial.begin(115200);
}

void loop() {
  uint32_t t0 = micros();
  uint32_t sum = work();
  uint32_t t1 = micros();
  Serial.printf(""" + id + @" sum=%08lx us=%lu\n"", (unsigned long)sum, (unsigned long)(t1 - t0));
  delay(1);
}
";
    }
}
