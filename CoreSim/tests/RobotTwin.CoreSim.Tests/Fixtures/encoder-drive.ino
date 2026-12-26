// Drives a two-wheeled vehicle on an L298N or a TB6612FNG board by its motors' encoders: 1400 counts ahead of each
// wheel (one turn of an N20 1:100 motor), a stop of half a second, and back. Each wheel's speed is held 50 times a
// second and the wheel that is ahead is held back. Channel A's edges raise the interrupts (left D2, right D3) and
// channel B (D4, D11) says which way it turns.
//   L298N:     ENA D5, IN1 D7, IN2 D8, ENB D6, IN3 D9, IN4 D10
//   TB6612FNG: PWMA D5, AIN1 D7, AIN2 D8, PWMB D6, BIN1 D9, BIN2 D10 (STBY on 5V)
const uint8_t A[] = {2, 3}, B[] = {4, 11}, SPEED[] = {5, 6}, AHEAD[] = {7, 9}, BACK[] = {8, 10};
const long TURN = 1400;
volatile long counts[2];
float held[2];
long last[2];

void leftEdge() { counts[0] += digitalRead(A[0]) == digitalRead(B[0]) ? -1 : 1; }
void rightEdge() { counts[1] += digitalRead(A[1]) == digitalRead(B[1]) ? -1 : 1; }

long read(uint8_t side) {
  noInterrupts();
  long n = counts[side];
  interrupts();
  return n;
}

void drive(uint8_t side, int duty) {
  digitalWrite(AHEAD[side], duty > 0);
  digitalWrite(BACK[side], duty < 0);
  analogWrite(SPEED[side], min(abs(duty), 255));
}

void stopBoth() {
  for (uint8_t s = 0; s < 2; s++) {
    digitalWrite(AHEAD[s], HIGH);
    digitalWrite(BACK[s], HIGH);
    analogWrite(SPEED[s], 255);
  }
}

void report(const char *what) {
  Serial.print(what);
  for (uint8_t s = 0; s < 2; s++) {
    Serial.print(' ');
    Serial.print(read(s));
  }
  Serial.println();
}

// Runs both wheels until each has come to its mark; counts per 20 ms is the speed asked for.
void go(long target, float speed) {
  held[0] = held[1] = 0;
  last[0] = read(0);
  last[1] = read(1);
  unsigned long next = millis();
  while (true) {
    long n[] = {read(0), read(1)};
    bool there = true;
    for (uint8_t s = 0; s < 2; s++) {
      float sign = speed > 0 ? 1 : -1;
      if ((target - n[s]) * sign > 0) there = false;
      float asked = speed - 0.05 * (n[s] - n[1 - s]);
      float error = asked - (n[s] - last[s]);
      last[s] = n[s];
      held[s] = constrain(held[s] + 1.0 * error, -255, 255);
      drive(s, (int)(held[s] + 2.0 * error));
    }
    if (there) break;
    next += 20;
    while ((long)(millis() - next) < 0) {}
  }
  stopBoth();
  delay(500);
}

void setup() {
  Serial.begin(115200);
  for (uint8_t s = 0; s < 2; s++) {
    pinMode(AHEAD[s], OUTPUT);
    pinMode(BACK[s], OUTPUT);
    pinMode(SPEED[s], OUTPUT);
    pinMode(B[s], INPUT);
    pinMode(A[s], INPUT);
  }
  attachInterrupt(digitalPinToInterrupt(A[0]), leftEdge, CHANGE);
  attachInterrupt(digitalPinToInterrupt(A[1]), rightEdge, CHANGE);
  stopBoth();
  delay(300);
  report("start");
  go(TURN, 30);
  report("ahead");
  go(0, -30);
  report("back");
}

void loop() {}
