/*
 * [ornek-uyum] The core's hash and text helpers, from the standards themselves: MD5 (RFC 1321), SHA-1 and SHA-2 (FIPS 180-4), SHA-3
 * (FIPS 202), hexadecimal and base64 (RFC 4648). Each block costs the sketch the time the ESP32 takes at 240 MHz, roughly.
 */
#include <math.h>
#include <vector>
#include "MD5Builder.h"
#include "PBKDF2_HMACBuilder.h"
#include "SHA1Builder.h"
#include "SHA2Builder.h"
#include "SHA3Builder.h"
#include "base64.h"
#include "rw_internal.h"

namespace {
inline uint32_t rol(uint32_t v, int n) { return (v << n) | (v >> (32 - n)); }
inline uint32_t ror(uint32_t v, int n) { return (v >> n) | (v << (32 - n)); }
inline uint64_t ror(uint64_t v, int n) { return (v >> n) | (v << (64 - n)); }
inline uint64_t rol(uint64_t v, int n) { return n ? (v << n) | (v >> (64 - n)) : v; }
inline uint32_t be32(const uint8_t* p) { return (uint32_t)p[0] << 24 | (uint32_t)p[1] << 16 | (uint32_t)p[2] << 8 | p[3]; }
inline uint32_t le32(const uint8_t* p) { return (uint32_t)p[3] << 24 | (uint32_t)p[2] << 16 | (uint32_t)p[1] << 8 | p[0]; }

/* Bytes into blocks: `run` gets each full one, the rest waits in `part`. */
template <typename F> void feed(const uint8_t* data, size_t len, uint8_t* part, size_t block, uint64_t& length, F run) {
    size_t have = (size_t)(length % block);
    length += len;
    while (len > 0) {
        size_t n = block - have < len ? block - have : len;
        memcpy(part + have, data, n);
        data += n;
        len -= n;
        have += n;
        if (have == block) {
            run(part);
            have = 0;
        }
    }
}

/* The end of an MD or SHA message: a 1 bit, zeros, and the length in bits in the last `tail` bytes. */
template <typename F> void finish(uint8_t* part, size_t block, size_t tail, uint64_t length, bool big, F run) {
    size_t have = (size_t)(length % block);
    part[have++] = 0x80;
    if (have > block - tail) {
        memset(part + have, 0, block - have);
        run(part);
        have = 0;
    }

    memset(part + have, 0, block - have);
    const uint64_t bits = length * 8;
    for (int i = 0; i < 8; i++) part[big ? block - 1 - i : block - 8 + i] = (uint8_t)(bits >> (8 * i));
    run(part);
}

/* The primes' roots the standards take their constants from, to the bit: 32 or 64 bits after the point. */
bool prime(uint32_t n) {
    for (uint32_t d = 2; d * d <= n; d++) if (n % d == 0) return false;
    return true;
}

/* floor(frac(p^(1/k)) * 2^64): the root by bisection over 128-bit integers would need wide products, so digit by digit in 32-bit limbs. */
struct Wide {
    uint32_t w[8];
};
Wide mul(const Wide& a, const Wide& b) {   // the product's low 256 bits
    Wide r{};
    for (int i = 0; i < 8; i++) {
        uint64_t carry = 0;
        for (int j = 0; i + j < 8; j++) {
            carry += (uint64_t)a.w[i] * b.w[j] + r.w[i + j];
            r.w[i + j] = (uint32_t)carry;
            carry >>= 32;
        }
    }

    return r;
}
uint64_t root(uint32_t p, int k) {
    // the largest x (8.64 fixed point) with x^k <= p * 2^(64 k)
    uint64_t whole = 0;
    while ((k == 2 ? (whole + 1) * (whole + 1) : (whole + 1) * (whole + 1) * (whole + 1)) <= p) whole++;
    Wide x{};
    x.w[2] = (uint32_t)whole;
    for (int bit = 63; bit >= 0; bit--) {
        Wide t = x;
        t.w[bit / 32] |= 1u << (bit % 32);
        Wide q = mul(t, t);
        if (k == 3) q = mul(q, t);
        const int at = 2 * k;   // the limb 2^(64 k) stands at
        uint64_t top = q.w[at] | (at + 1 < 8 ? (uint64_t)q.w[at + 1] << 32 : 0);
        if (top < p) x = t;     // the fraction is never exactly nought: no root of a prime is whole
    }

    return (uint64_t)x.w[1] << 32 | x.w[0];
}

struct Sha2Constants {
    uint64_t k[80], h[16];
    Sha2Constants() {
        uint32_t p = 2;
        for (int i = 0; i < 80; p++) {
            if (!prime(p)) continue;
            k[i] = root(p, 3);
            if (i < 16) h[i] = root(p, 2);
            i++;
        }
    }
};
const Sha2Constants& sha2() {
    static const Sha2Constants c;
    return c;
}
}  // namespace

/* ---------------------------------------------------------------- hexadecimal, base64 */
static int hex_digit(char c) { return c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1; }

size_t HEXBuilder::hex2bytes(unsigned char* out, size_t maxlen, const char* in) {
    size_t n = 0;
    while (in[0] && in[1]) {
        const int hi = hex_digit(in[0]), lo = hex_digit(in[1]);
        if (hi < 0 || lo < 0) break;
        if (n < maxlen) out[n] = (unsigned char)(hi << 4 | lo);
        n++;
        in += 2;
    }

    return n;
}

size_t HEXBuilder::bytes2hex(char* out, size_t maxlen, const unsigned char* in, size_t len) {
    static const char digits[] = "0123456789abcdef";
    size_t n = 0;
    for (size_t i = 0; i < len && n + 2 < maxlen; i++) {
        out[n++] = digits[in[i] >> 4];
        out[n++] = digits[in[i] & 15];
    }

    if (maxlen) out[n] = 0;
    return len * 2 + 1;
}

String HEXBuilder::bytes2hex(const unsigned char* in, size_t len) {
    std::vector<char> text(len * 2 + 1);
    bytes2hex(text.data(), text.size(), in, len);
    return String(text.data());
}

bool HEXBuilder::isHexString(const char* str, size_t len) {
    for (size_t i = 0; i < len; i++) if (hex_digit(str[i]) < 0) return false;
    return true;
}

String base64::encode(const uint8_t* data, size_t length) {
    static const char set[] = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    std::vector<char> text;
    for (size_t i = 0; i < length; i += 3) {
        const uint32_t v = (uint32_t)data[i] << 16 | (i + 1 < length ? (uint32_t)data[i + 1] << 8 : 0) | (i + 2 < length ? data[i + 2] : 0);
        text.push_back(set[v >> 18]);
        text.push_back(set[v >> 12 & 63]);
        text.push_back(i + 1 < length ? set[v >> 6 & 63] : '=');
        text.push_back(i + 2 < length ? set[v & 63] : '=');
    }

    text.push_back(0);
    return String(text.data());
}

String base64::decode(const char* data, size_t length) {
    String text;
    uint32_t v = 0;
    int bits = 0;
    for (size_t i = 0; i < length; i++) {
        const char c = data[i];
        const int d = c >= 'A' && c <= 'Z' ? c - 'A' : c >= 'a' && c <= 'z' ? c - 'a' + 26 : c >= '0' && c <= '9' ? c - '0' + 52 : c == '+' ? 62 : c == '/' ? 63 : -1;
        if (d < 0) continue;
        v = v << 6 | (uint32_t)d;
        bits += 6;
        if (bits < 8) continue;
        bits -= 8;
        text += (char)(v >> bits & 0xFF);
    }

    return text;
}

/* ---------------------------------------------------------------- what the hashes share */
void HashBuilder::addHexString(const char* data) {
    std::vector<uint8_t> bytes(strlen(data) / 2 + 1);
    add(bytes.data(), hex2bytes(bytes.data(), bytes.size(), data));
}

bool HashBuilder::addStream(Stream& stream, const size_t maxLen) {
    uint8_t part[512];
    size_t left = maxLen;
    while (left > 0) {
        const size_t n = stream.readBytes((char*)part, left < sizeof part ? left : sizeof part);
        if (n == 0) return false;
        add(part, n);
        left -= n;
    }

    return true;
}

void HashBuilder::getChars(char* output) {
    uint8_t out[64];
    getBytes(out);
    bytes2hex(output, getHashSize() * 2 + 1, out, getHashSize());
}

String HashBuilder::toString() {
    char text[129];
    getChars(text);
    return String(text);
}

/* ---------------------------------------------------------------- MD5 */
void MD5Builder::begin() {
    static const uint32_t h[4] = {0x67452301u, 0xefcdab89u, 0x98badcfeu, 0x10325476u};
    memcpy(_h, h, sizeof h);
    _length = 0;
    memset(_out, 0, sizeof _out);
}

void MD5Builder::block(const uint8_t* p) {
    static const uint8_t shift[4][4] = {{7, 12, 17, 22}, {5, 9, 14, 20}, {4, 11, 16, 23}, {6, 10, 15, 21}};
    uint32_t a = _h[0], b = _h[1], c = _h[2], d = _h[3];
    for (int i = 0; i < 64; i++) {
        uint32_t f;
        int g;
        switch (i / 16) {
            case 0: f = (b & c) | (~b & d); g = i; break;
            case 1: f = (d & b) | (~d & c); g = (5 * i + 1) % 16; break;
            case 2: f = b ^ c ^ d; g = (3 * i + 5) % 16; break;
            default: f = c ^ (b | ~d); g = 7 * i % 16; break;
        }

        f += a + (uint32_t)(int64_t)(fabs(sin((double)(i + 1))) * 4294967296.0) + le32(p + 4 * g);
        a = d;
        d = c;
        c = b;
        b += rol(f, shift[i / 16][i % 4]);
    }

    _h[0] += a;
    _h[1] += b;
    _h[2] += c;
    _h[3] += d;
    rw::charge(rw::cost(4000.0));
}

void MD5Builder::add(const uint8_t* data, size_t len) { feed(data, len, _part, 64, _length, [this](const uint8_t* p) { block(p); }); }
void MD5Builder::calculate() {
    finish(_part, 64, 8, _length, false, [this](const uint8_t* p) { block(p); });
    for (int i = 0; i < 16; i++) _out[i] = (uint8_t)(_h[i / 4] >> (8 * (i % 4)));
}
void MD5Builder::getBytes(uint8_t* output) { memcpy(output, _out, 16); }

/* ---------------------------------------------------------------- SHA-1 */
void SHA1Builder::begin() {
    static const uint32_t h[5] = {0x67452301u, 0xefcdab89u, 0x98badcfeu, 0x10325476u, 0xc3d2e1f0u};
    memcpy(_h, h, sizeof h);
    _length = 0;
    memset(_out, 0, sizeof _out);
}

void SHA1Builder::block(const uint8_t* p) {
    uint32_t w[80];
    for (int i = 0; i < 16; i++) w[i] = be32(p + 4 * i);
    for (int i = 16; i < 80; i++) w[i] = rol(w[i - 3] ^ w[i - 8] ^ w[i - 14] ^ w[i - 16], 1);
    uint32_t a = _h[0], b = _h[1], c = _h[2], d = _h[3], e = _h[4];
    for (int i = 0; i < 80; i++) {
        const uint32_t f = i < 20 ? ((b & c) | (~b & d)) + 0x5a827999u
                         : i < 40 ? (b ^ c ^ d) + 0x6ed9eba1u
                         : i < 60 ? ((b & c) | (b & d) | (c & d)) + 0x8f1bbcdcu
                                  : (b ^ c ^ d) + 0xca62c1d6u;
        const uint32_t t = rol(a, 5) + f + e + w[i];
        e = d;
        d = c;
        c = rol(b, 30);
        b = a;
        a = t;
    }

    _h[0] += a;
    _h[1] += b;
    _h[2] += c;
    _h[3] += d;
    _h[4] += e;
    rw::charge(rw::cost(8000.0));
}

void SHA1Builder::add(const uint8_t* data, size_t len) { feed(data, len, _part, 64, _length, [this](const uint8_t* p) { block(p); }); }
void SHA1Builder::calculate() {
    finish(_part, 64, 8, _length, true, [this](const uint8_t* p) { block(p); });
    for (int i = 0; i < 20; i++) _out[i] = (uint8_t)(_h[i / 4] >> (24 - 8 * (i % 4)));
}
void SHA1Builder::getBytes(uint8_t* output) { memcpy(output, _out, 20); }

/* ---------------------------------------------------------------- SHA-2 */
void SHA2Builder::begin() {
    const Sha2Constants& c = sha2();
    for (int i = 0; i < 8; i++) {
        // the square roots of the first eight primes, or for the shorter two of the ninth to the sixteenth
        const uint64_t first = c.h[i], second = c.h[8 + i];
        _h[i] = _size == 64 ? first : _size == 48 ? second : _size == 32 ? first >> 32 : second & 0xFFFFFFFFull;
    }

    _length = 0;
    memset(_out, 0, sizeof _out);
}

void SHA2Builder::block(const uint8_t* p) {
    const Sha2Constants& k = sha2();
    if (_block == 64) {
        uint32_t w[64], v[8];
        for (int i = 0; i < 16; i++) w[i] = be32(p + 4 * i);
        for (int i = 16; i < 64; i++) {
            const uint32_t s0 = ror(w[i - 15], 7) ^ ror(w[i - 15], 18) ^ (w[i - 15] >> 3), s1 = ror(w[i - 2], 17) ^ ror(w[i - 2], 19) ^ (w[i - 2] >> 10);
            w[i] = w[i - 16] + s0 + w[i - 7] + s1;
        }

        for (int i = 0; i < 8; i++) v[i] = (uint32_t)_h[i];
        for (int i = 0; i < 64; i++) {
            const uint32_t s1 = ror(v[4], 6) ^ ror(v[4], 11) ^ ror(v[4], 25), ch = (v[4] & v[5]) ^ (~v[4] & v[6]);
            const uint32_t t1 = v[7] + s1 + ch + (uint32_t)(k.k[i] >> 32) + w[i];
            const uint32_t s0 = ror(v[0], 2) ^ ror(v[0], 13) ^ ror(v[0], 22), maj = (v[0] & v[1]) ^ (v[0] & v[2]) ^ (v[1] & v[2]);
            for (int j = 7; j > 0; j--) v[j] = v[j - 1];
            v[4] += t1;
            v[0] = t1 + s0 + maj;
        }

        for (int i = 0; i < 8; i++) _h[i] = (uint32_t)(_h[i] + v[i]);
        rw::charge(rw::cost(12000.0));
        return;
    }

    uint64_t w[80], v[8];
    for (int i = 0; i < 16; i++) w[i] = (uint64_t)be32(p + 8 * i) << 32 | be32(p + 8 * i + 4);
    for (int i = 16; i < 80; i++) {
        const uint64_t s0 = ror(w[i - 15], 1) ^ ror(w[i - 15], 8) ^ (w[i - 15] >> 7), s1 = ror(w[i - 2], 19) ^ ror(w[i - 2], 61) ^ (w[i - 2] >> 6);
        w[i] = w[i - 16] + s0 + w[i - 7] + s1;
    }

    memcpy(v, _h, sizeof v);
    for (int i = 0; i < 80; i++) {
        const uint64_t s1 = ror(v[4], 14) ^ ror(v[4], 18) ^ ror(v[4], 41), ch = (v[4] & v[5]) ^ (~v[4] & v[6]);
        const uint64_t t1 = v[7] + s1 + ch + k.k[i] + w[i];
        const uint64_t s0 = ror(v[0], 28) ^ ror(v[0], 34) ^ ror(v[0], 39), maj = (v[0] & v[1]) ^ (v[0] & v[2]) ^ (v[1] & v[2]);
        for (int j = 7; j > 0; j--) v[j] = v[j - 1];
        v[4] += t1;
        v[0] = t1 + s0 + maj;
    }

    for (int i = 0; i < 8; i++) _h[i] += v[i];
    rw::charge(rw::cost(40000.0));
}

void SHA2Builder::add(const uint8_t* data, size_t len) { feed(data, len, _part, _block, _length, [this](const uint8_t* p) { block(p); }); }
void SHA2Builder::calculate() {
    finish(_part, _block, _block / 8, _length, true, [this](const uint8_t* p) { block(p); });
    const size_t word = _block / 16;
    for (size_t i = 0; i < _size; i++) _out[i] = (uint8_t)(_h[i / word] >> (8 * (word - 1 - i % word)));
}
void SHA2Builder::getBytes(uint8_t* output) { memcpy(output, _out, _size); }

/* ---------------------------------------------------------------- SHA-3 */
void SHA3Builder::begin() {
    memset(_s, 0, sizeof _s);
    _at = 0;
    memset(_out, 0, sizeof _out);
}

void SHA3Builder::permute() {
    uint8_t lfsr = 1;
    for (int round = 0; round < 24; round++) {
        uint64_t c[5];
        for (int x = 0; x < 5; x++) c[x] = _s[x] ^ _s[x + 5] ^ _s[x + 10] ^ _s[x + 15] ^ _s[x + 20];
        for (int x = 0; x < 5; x++) {
            const uint64_t d = c[(x + 4) % 5] ^ rol(c[(x + 1) % 5], 1);
            for (int y = 0; y < 25; y += 5) _s[x + y] ^= d;
        }

        // rho and pi: each lane turned by a triangular number and moved to where (y, 2x + 3y) says
        int x = 1, y = 0;
        uint64_t lane = _s[1];
        for (int t = 0; t < 24; t++) {
            const int ny = (2 * x + 3 * y) % 5;
            x = y;
            y = ny;
            const uint64_t next = _s[x + 5 * y];
            _s[x + 5 * y] = rol(lane, (t + 1) * (t + 2) / 2 % 64);
            lane = next;
        }

        for (int row = 0; row < 25; row += 5) {
            uint64_t r[5];
            memcpy(r, _s + row, sizeof r);
            for (int i = 0; i < 5; i++) _s[row + i] = r[i] ^ (~r[(i + 1) % 5] & r[(i + 2) % 5]);
        }

        for (int j = 0; j < 7; j++) {   // iota: the round's constant, a bit at a time from x^8 + x^6 + x^5 + x^4 + 1
            if (lfsr & 1) _s[0] ^= 1ull << ((1 << j) - 1);
            lfsr = (uint8_t)((lfsr << 1) ^ ((lfsr >> 7) * 0x71));
        }
    }

    rw::charge(rw::cost(25000.0));
}

void SHA3Builder::add(const uint8_t* data, size_t len) {
    for (size_t i = 0; i < len; i++) {
        _s[_at / 8] ^= (uint64_t)data[i] << (8 * (_at % 8));
        if (++_at == _rate) {
            permute();
            _at = 0;
        }
    }
}

void SHA3Builder::calculate() {
    _s[_at / 8] ^= 0x06ull << (8 * (_at % 8));
    _s[(_rate - 1) / 8] ^= 0x80ull << (8 * ((_rate - 1) % 8));
    permute();
    for (size_t i = 0; i < _size; i++) _out[i] = (uint8_t)(_s[i / 8] >> (8 * (i % 8)));
}
void SHA3Builder::getBytes(uint8_t* output) { memcpy(output, _out, _size); }

/* ---------------------------------------------------------------- with a key: HMAC, PBKDF2 */
void HMACBuilder::setKey(const uint8_t* key, size_t keyLen) {
    memset(_key, 0, sizeof _key);
    if (!_hash) return;
    if (keyLen > _block) {   // a key longer than a block is its own hash
        _hash->begin();
        _hash->add(key, keyLen);
        _hash->calculate();
        _hash->getBytes(_key);
    } else {
        memcpy(_key, key, keyLen);
    }
}

void HMACBuilder::pad(uint8_t with) {
    uint8_t block[sizeof _key];
    const size_t n = _block;
    for (size_t i = 0; i < n; i++) block[i] = _key[i] ^ with;
    _hash->begin();
    _hash->add(block, n);
}

void HMACBuilder::begin() {
    if (_hash) pad(0x36);
}

void HMACBuilder::calculate() {
    if (!_hash) return;
    uint8_t inner[64];
    _hash->calculate();
    _hash->getBytes(inner);
    pad(0x5C);
    _hash->add(inner, _hash->getHashSize());
    _hash->calculate();
    _hash->getBytes(_out);
}

void PBKDF2_HMACBuilder::calculate() {
    _out.assign(getHashSize(), 0);
    if (!_hash || _out.empty()) return;
    HMACBuilder mac(_hash);
    mac.setKey(_password);
    const size_t n = _hash->getHashSize();
    uint8_t u[64], t[64];
    for (size_t at = 0, block = 1; at < _out.size(); at += n, block++) {
        const uint8_t index[4] = {(uint8_t)(block >> 24), (uint8_t)(block >> 16), (uint8_t)(block >> 8), (uint8_t)block};
        mac.begin();
        mac.add(_salt.data(), _salt.size());
        mac.add(index, 4);
        mac.calculate();
        mac.getBytes(u);
        memcpy(t, u, n);
        for (uint32_t i = 1; i < _iterations; i++) {
            mac.begin();
            mac.add(u, n);
            mac.calculate();
            mac.getBytes(u);
            for (size_t k = 0; k < n; k++) t[k] ^= u[k];
        }

        for (size_t k = 0; k < n && at + k < _out.size(); k++) _out[at + k] = t[k];
    }
}
