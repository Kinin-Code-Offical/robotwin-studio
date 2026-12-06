// RobotWin Studio: the line follower's sketch on a real Uno in the loop (RobotWinHil, RWHIL/1).
// Upload it to an Uno on USB, then in the simulation: hil.connect {board: "Arduino Uno", port: "COM5"}.
// The real board reads the simulated line sensor and drives the simulated motors; its real pins do the same.
#include <RobotWinHil.h>

const int SENSOR[5] = {A0, A1, A2, A3, A4};
const int AIN1 = 5, AIN2 = 9, BIN1 = 6, BIN2 = 10;

const int BASE = 95;        // düz hız (0-255)
const float KP = 38.0;      // oransal kazanç
const float KD = 120.0;     // türev kazancı
const int SEARCH = 90;      // çizgi kaybolunca dönüş hızı

float lastError = 0;
unsigned long lostSince = 0;

void motor(int in1, int in2, int speed) {
  speed = constrain(speed, -255, 255);
  if (speed >= 0) {
    RobotWinHil.analogWrite(in1, speed);
    RobotWinHil.analogWrite(in2, 0);
  } else {
    RobotWinHil.analogWrite(in1, 0);
    RobotWinHil.analogWrite(in2, -speed);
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
  RobotWinHil.begin(Serial);
}

void loop() {
  int black[5];
  int count = 0;
  float sum = 0;
  for (int i = 0; i < 5; i++) {
    black[i] = RobotWinHil.digitalRead(SENSOR[i]) == HIGH ? 1 : 0;
    if (black[i]) {
      count++;
      sum += (i - 2);          // -2 sol ... +2 sag
    }
  }

  int left, right;
  if (count > 0) {
    float error = sum / count;  // + = cizgi sagda
    float d = error - lastError;
    lastError = error;
    float turn = KP * error + KD * d;
    left = BASE + (int)turn;
    right = BASE - (int)turn;
    lostSince = 0;
  } else {
    // Cizgi yok: son gorulen tarafa yerinde don.
    if (lostSince == 0) lostSince = millis();
    if (lastError >= 0) { left = SEARCH; right = -SEARCH; }
    else { left = -SEARCH; right = SEARCH; }
  }

  drive(left, right);

  RobotWinHil.delay(2);
}
