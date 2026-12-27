// RobotWin Studio örneği: HC-SR04 ile engelden kaçan robot.
// HC-SR04: TRIG = D9, ECHO = D10.
// TB6612FNG: sol hız D5, sol yön D7 ve D8; sağ hız D6, sağ yön D11 ve D12.
// Önü açıkken düz gider, engele yaklaşınca sola kırar, dibine gelirse geri çekilip döner.
const int TRIG = 9, ECHO = 10;
const int LEFT = 5, LEFT_FWD = 7, LEFT_BACK = 8;
const int RIGHT = 6, RIGHT_FWD = 11, RIGHT_BACK = 12;
float last = 0;
int same = 0;             // art arda kaç ölçüm aynı çıktı

float distanceCm() {
  digitalWrite(TRIG, LOW);
  delayMicroseconds(2);
  digitalWrite(TRIG, HIGH);
  delayMicroseconds(10);
  digitalWrite(TRIG, LOW);
  unsigned long us = pulseIn(ECHO, HIGH, 30000UL);
  return us == 0 ? 400.0 : us / 58.0;
}

void drive(int left, int right) {   // eksi değer geri
  digitalWrite(LEFT_FWD, left > 0);
  digitalWrite(LEFT_BACK, left < 0);
  analogWrite(LEFT, abs(left));
  digitalWrite(RIGHT_FWD, right > 0);
  digitalWrite(RIGHT_BACK, right < 0);
  analogWrite(RIGHT, abs(right));
}

void backOff() {
  drive(-150, -150);
  delay(450);
  drive(-150, 150);       // olduğu yerde sola dön
  delay(350);
  same = 0;
}

void setup() {
  pinMode(TRIG, OUTPUT);
  pinMode(ECHO, INPUT);
  for (int pin = 5; pin <= 8; pin++) pinMode(pin, OUTPUT);
  pinMode(RIGHT_FWD, OUTPUT);
  pinMode(RIGHT_BACK, OUTPUT);
  Serial.begin(9600);
  Serial.println("Engelden kacan robot hazir");
}

void loop() {
  float d = distanceCm();
  same = abs(d - last) < 1 ? same + 1 : 0;
  last = d;
  Serial.print("mesafe: ");
  Serial.print(d, 1);
  Serial.println(" cm");
  if (d < 20 || same > 40) {
    backOff();            // çok yakın, ya da gittiği halde ölçüm değişmiyor: takılmış
  } else if (d < 45) {
    drive(110, 170);      // yaklaşıyor: sola kır
  } else {
    drive(170, 170);      // düz git
  }
  delay(30);
}
