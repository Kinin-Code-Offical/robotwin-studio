// RobotWin Studio örneği: 5 kanallı dijital çizgi sensörüyle çizgi izleyen robot.
// Sensör OUT1 (sol) ... OUT5 (sağ) -> A0 ... A4.  LOW = beyaz zemin, HIGH = siyah bant.
// DRV8833: sol motor AIN1 = D5, AIN2 = D9; sağ motor BIN1 = D6, BIN2 = D10 (hepsi PWM).
// PD kontrol: bant ortadaysa düz gider; bant kaybolursa kısa süre düz sürer, sonra son gördüğü
// yana dönerek genişleyen bir sarmalla arar.
// Mat bantta iyi izler; solmuş bantta sensörler beyaz görür, parlak bant pencere ışığını
// sensöre yansıtınca o da beyaz okunur ve robot çizgiyi kaybeder.

const int SENSOR[5] = {A0, A1, A2, A3, A4};
const int AIN1 = 5, AIN2 = 9, BIN1 = 6, BIN2 = 10;

const int BASE = 68;        // düz hız (0-255)
const float KP = 40.0;      // oransal kazanç
const float KD = 60.0;      // türev kazancı
const int SEARCH = 75;      // çizgiyi ararken dıştaki tekerin hızı
const long COAST = 800;     // çizgi kaybolunca bu kadar ms düz gider

float lastError = 0;
float slowError = 0;        // hatanın 40 ms'lik ortalaması: türev bunun farkı
unsigned long lastPrint = 0;
unsigned long lostSince = 0;

void motor(int in1, int in2, int speed) {
  speed = constrain(speed, -255, 255);
  if (speed >= 0) {
    analogWrite(in1, speed);
    analogWrite(in2, 0);
  } else {
    analogWrite(in1, 0);
    analogWrite(in2, -speed);
  }
}

void drive(int left, int right) {
  motor(AIN1, AIN2, left);
  motor(BIN1, BIN2, right);
}

void setup() {
  for (int i = 0; i < 5; i++) pinMode(SENSOR[i], INPUT);
  pinMode(AIN1, OUTPUT);
  pinMode(AIN2, OUTPUT);
  pinMode(BIN1, OUTPUT);
  pinMode(BIN2, OUTPUT);
  Serial.begin(115200);
  Serial.println("Cizgi izleyen robot hazir (S: sol..sag, 1 = siyah)");
}

void loop() {
  int black[5];
  int count = 0;
  float sum = 0;
  for (int i = 0; i < 5; i++) {
    black[i] = digitalRead(SENSOR[i]) == HIGH ? 1 : 0;
    if (black[i]) {
      count++;
      sum += (i - 2);          // -2 sol ... +2 sag
    }
  }

  int left, right;
  if (count > 0 && count < 5) {
    float error = sum / count;  // + = cizgi sagda
    if (lostSince != 0) slowError = error;   // cizgi yeniden bulundu
    slowError += (error - slowError) * 0.05;
    lastError = error;
    float turn = KP * error + KD * (error - slowError);
    left = BASE + (int)turn;
    right = BASE - (int)turn;
    lostSince = 0;
  } else {
    // Cizgi yok: kisa sure duz git, sonra son gorulen yana, genisleyen bir sarmalla ara.
    // Hepsi siyahsa ortunun disina cikilmistir: hemen ve dar don.
    if (lostSince == 0) lostSince = millis();
    long search = (long)(millis() - lostSince) - COAST;
    if (search < 0 && count == 0) {
      left = right = BASE;
    } else {
      int widest = count == 0 ? SEARCH * 2 / 3 : SEARCH / 4;
      int inner = min(widest, (int)(max(0L, search) / 40) - SEARCH);
      left = lastError >= 0 ? SEARCH : inner;
      right = lastError >= 0 ? inner : SEARCH;
    }
  }

  drive(left, right);

  if (millis() - lastPrint >= 100) {
    lastPrint = millis();
    Serial.print("S:");
    for (int i = 0; i < 5; i++) Serial.print(black[i]);
    Serial.print(count == 0 ? " CIZGI YOK" : " hata ");
    if (count > 0) Serial.print(lastError, 1);
    Serial.print(" L:");
    Serial.print(left);
    Serial.print(" R:");
    Serial.println(right);
  }

  delay(2);
}
