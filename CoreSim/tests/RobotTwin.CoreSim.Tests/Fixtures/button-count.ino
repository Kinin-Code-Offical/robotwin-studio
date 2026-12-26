// Counts a button's presses on D2 twice: every falling edge by its interrupt, and once the pin has stood still for 10 ms.
volatile unsigned int edges = 0;
unsigned int presses = 0;

void onFall() { edges++; }

void setup() {
  pinMode(2, INPUT_PULLUP);
  attachInterrupt(digitalPinToInterrupt(2), onFall, FALLING);
  Serial.begin(115200);
}

void loop() {
  static bool last = HIGH, held = HIGH;
  static unsigned long since = 0;
  bool now = digitalRead(2);
  if (now != last) {
    last = now;
    since = millis();
  }

  if (now != held && millis() - since >= 10) {
    held = now;
    if (held == HIGH) return;
    presses++;
    noInterrupts();
    unsigned int seen = edges;
    interrupts();
    Serial.print(seen);
    Serial.print(' ');
    Serial.println(presses);
  }
}
