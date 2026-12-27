// T8x8 vidalı mille Z ekseni: A4988 (tam adım: MS1-MS3 boşta), DIR D2'de, STEP D3'te, EN D8'de.
// Arabayı 40 mm kaldırıp indirir; hızı AccelStepper gibi yamuk bir rampayla değiştirir: tam hızda kalkan
// step motor adım kaçırır, sabit ivmeyle hızlanan ise izler. Kütüphane yok.
// Turda 200 tam adım, turda 8 mm: milimetrede 25 adım.

const int DIR_PIN = 2;
const int STEP_PIN = 3;
const int EN_PIN = 8;
const long STEPS_PER_MM = 25;

#ifdef LANG_EN
#define MSG_READY "Z axis ready"
#define MSG_UP "Up 40 mm"
#define MSG_DOWN "Down 40 mm"
#define MSG_AT "Position (mm): "
#else
#define MSG_READY "Z ekseni hazir"
#define MSG_UP "Yukari 40 mm"
#define MSG_DOWN "Asagi 40 mm"
#define MSG_AT "Konum (mm): "
#endif

long position = 0;   // başladığı yerden adım

// Verilen adım kadar gider (artı: yukarı): yavaş kalkıştan vmax'a çıkar, sonra durana kadar yavaşlar, ivme sabittir
// (adım/s ve adım/s^2): her adımdan sonra hız v + a/v olur, kalan adım v^2 / 2a olunca yavaşlamaya başlar.
void moveSteps(long steps, float vmax, float accel) {
  // DIR LOW iken dönen sağ vida somununu kaldırır.
  digitalWrite(DIR_PIN, steps > 0 ? LOW : HIGH);
  delayMicroseconds(5);
  long n = steps > 0 ? steps : -steps;
  const float vmin = 300.0;   // rotorun kendi salınımının üstü: mıknatısların tuttuğu rotor saniyede 100-200 tam adımda çınlar,
                              // orada kalkış onu adımından atabilir
  float v = vmin;
  for (long i = 0; i < n; i++) {
    long left = n - i;
    if (left <= (long)(v * v / (2.0 * accel))) {
      v -= accel / v;
      if (v < vmin) v = vmin;
    } else if (v < vmax) {
      v += accel / v;
      if (v > vmax) v = vmax;
    }

    unsigned long period = (unsigned long)(1000000.0 / v);
    digitalWrite(STEP_PIN, HIGH);
    delayMicroseconds(2);
    digitalWrite(STEP_PIN, LOW);
    delayMicroseconds(period > 60 ? period - 60 : 1);   // yukarıdaki hesap yaklaşık bu kadar sürer
    position += steps > 0 ? 1 : -1;
  }
}

void setup() {
  pinMode(DIR_PIN, OUTPUT);
  pinMode(STEP_PIN, OUTPUT);
  pinMode(EN_PIN, OUTPUT);
  digitalWrite(EN_PIN, LOW);   // A4988 EN LOW iken çalışır
  Serial.begin(9600);
  Serial.println(MSG_READY);
  delay(200);
}

void loop() {
  Serial.println(MSG_UP);
  moveSteps(40 * STEPS_PER_MM, 800, 3000);
  Serial.print(MSG_AT);
  Serial.println(position / STEPS_PER_MM);
  delay(400);
  Serial.println(MSG_DOWN);
  moveSteps(-40 * STEPS_PER_MM, 800, 3000);
  Serial.print(MSG_AT);
  Serial.println(position / STEPS_PER_MM);
  delay(400);
}
