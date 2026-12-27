// Kütüphanesiz iki eklemli servo kol: D9'da (omuz) ve D10'da (dirsek)
// 50 Hz'lik darbe dizileri. Omuz 2 derecelik adımlarla 0..180 derece döner;
// dirsek aynı yönde aralığın yarısını (45..135) izler: kol gerçek iki eklemli
// bir kol gibi kıvrılıp uzanır. Durum seri porta yazılır.
const int SERVO_A = 9;
const int SERVO_B = 10;

void pulse(int pin, int us) {
  digitalWrite(pin, HIGH);
  delayMicroseconds(us);
  digitalWrite(pin, LOW);
}

int angleToUs(int angle) { return 544 + (long)angle * (2400 - 544) / 180; }

void setup() {
  pinMode(SERVO_A, OUTPUT);
  pinMode(SERVO_B, OUTPUT);
  Serial.begin(9600);
  Serial.println("Servo tarama basladi");
}

int angle = 0, step = 2;

void loop() {
  pulse(SERVO_A, angleToUs(angle));
  pulse(SERVO_B, angleToUs(45 + angle / 2));
  delay(16);
  angle += step;
  if (angle >= 180 || angle <= 0) {
    step = -step;
    Serial.print("Aci: ");
    Serial.println(angle);
  }
}
