/*
 * [fs] LittleFS and SPIFFS over the board's flash (rw_flash.cpp). Both mount the data partition ("spiffs", 0x170000
 * bytes in the default partition table), as on the chip: whichever formatted it mounts it, the other does not. The
 * partition holds a directory record (every file and directory, its size and time) and each file's bytes under a key
 * made from its path. A file is read whole when opened and written back when flushed or closed (LittleFS commits on
 * close and sync too). LittleFS has directories (a file's folder must exist unless open() may create it) and names of
 * up to 63 characters; SPIFFS is flat (a '/' is part of the name) with paths of up to 31 characters. The space used is
 * counted as they count it: LittleFS in 4 KiB blocks (small files inline in their directory), SPIFFS in 256-byte pages.
 * The log lines are the core's for the mistakes it reports.
 */
#include "FS.h"
#include "LittleFS.h"
#include "SPIFFS.h"
#include "rw_internal.h"
#include <map>
#include <string>
#include <vector>
#include <string.h>

namespace fs {

struct Entry {
    bool dir;
    uint32_t size;
    uint32_t mtime;
};

class Volume {
public:
    explicit Volume(bool littlefs) : _littlefs(littlefs) {}

    bool littlefs() const { return _littlefs; }
    bool mounted() const { return _mounted; }
    const char* base() const { return _base.c_str(); }
    int& openCount() { return _open; }
    int maxOpen() const { return _maxOpen; }
    std::map<std::string, Entry>& index() { return _index; }

    static constexpr size_t kPartition = 0x170000;
    static constexpr const char* kFormat = "fs/spiffs/.fmt";
    static constexpr const char* kIndex = "fs/spiffs/.index";

    bool mount(bool formatOnFail, const char* basePath, int maxOpenFiles) {
        if (_mounted) return true;
        char fmt[16] = {0};
        int n = rw::flash_read(kFormat, fmt, (int)sizeof fmt - 1);
        bool ours = n > 0 && strcmp(fmt, _littlefs ? "littlefs" : "spiffs") == 0;
        if (!ours) {
            if (!formatOnFail) {
                rw::log(RW_LOG_ERROR, _littlefs ? "[%6lu][E][LittleFS.cpp:%d] begin(): Mounting LittleFS failed! Error: -1"
                                                : "[%6lu][E][SPIFFS.cpp:%d] begin(): Mounting SPIFFS failed! Error: -1",
                        (unsigned long)(rw::uptime_ns() / 1000000ull), _littlefs ? 79 : 89);
                return false;
            }

            if (!formatPartition()) return false;
        }

        _base = basePath && *basePath ? basePath : (_littlefs ? "/littlefs" : "/spiffs");
        _maxOpen = maxOpenFiles > 0 ? maxOpenFiles : 10;
        loadIndex();
        _mounted = true;
        rw::charge(rw::cost(5000000.0));   // mounting reads the partition's metadata
        return true;
    }

    void unmount() { _mounted = false; }

    bool formatPartition() {
        // erasing the partition takes the chip seconds; here what it does: every file and the directory gone
        rw::flash_erase("fs/spiffs/*");
        rw::charge(rw::cost(200000000.0));
        rw::flash_write(kFormat, _littlefs ? "littlefs" : "spiffs", _littlefs ? 8 : 6);
        _index.clear();
        if (_littlefs) _index["/"] = Entry{true, 0, (uint32_t)rw::wall_clock()};
        saveIndex();
        return true;
    }

    void loadIndex() {
        _index.clear();
        int n = rw::flash_read(kIndex, nullptr, 0);
        if (n > 0) {
            std::vector<uint8_t> buf((size_t)n);
            rw::flash_read(kIndex, buf.data(), n);
            size_t at = 0;
            while (at + 11 <= buf.size()) {
                Entry e;
                e.dir = buf[at] != 0;
                memcpy(&e.size, &buf[at + 1], 4);
                memcpy(&e.mtime, &buf[at + 5], 4);
                uint16_t len;
                memcpy(&len, &buf[at + 9], 2);
                at += 11;
                if (at + len > buf.size()) break;
                _index[std::string((const char*)&buf[at], len)] = e;
                at += len;
            }
        }

        if (_littlefs && !_index.count("/")) _index["/"] = Entry{true, 0, 0};
    }

    void saveIndex() {
        std::vector<uint8_t> buf;
        for (auto& kv : _index) {
            uint8_t head[11];
            head[0] = kv.second.dir ? 1 : 0;
            memcpy(&head[1], &kv.second.size, 4);
            memcpy(&head[5], &kv.second.mtime, 4);
            uint16_t len = (uint16_t)kv.first.size();
            memcpy(&head[9], &len, 2);
            buf.insert(buf.end(), head, head + 11);
            buf.insert(buf.end(), kv.first.begin(), kv.first.end());
        }

        rw::flash_write(kIndex, buf.data(), (int)buf.size());
    }

    static std::string key(const std::string& path) {
        uint64_t h = 1469598103934665603ull;   // FNV-1a
        for (unsigned char c : path) {
            h ^= c;
            h *= 1099511628211ull;
        }

        char k[40];
        snprintf(k, sizeof k, "fs/spiffs/f%016llx", (unsigned long long)h);
        return k;
    }

    /* "/a//b/" -> "/a/b"; false when it is not an absolute path or a name is too long */
    bool normal(const char* path, std::string& out) const {
        if (!path || path[0] != '/') return false;
        out.clear();
        for (const char* p = path; *p; p++) {
            if (*p == '/' && !out.empty() && out.back() == '/') continue;
            out.push_back(*p);
        }

        if (out.size() > 1 && out.back() == '/') out.pop_back();
        if (!_littlefs) return out.size() <= 31;
        size_t start = 1;
        while (start < out.size()) {
            size_t end = out.find('/', start);
            if (end == std::string::npos) end = out.size();
            if (end - start > 63) return false;
            start = end + 1;
        }

        return true;
    }

    static std::string parent(const std::string& path) {
        size_t slash = path.rfind('/');
        return slash == 0 ? std::string("/") : path.substr(0, slash);
    }

    size_t used() const {
        size_t bytes = 0;
        if (_littlefs) {
            bytes = 2 * 4096;   // the superblock pair
            for (auto& kv : _index) {
                if (kv.second.dir) bytes += 2 * 4096;   // a directory's metadata pair
                else if (kv.second.size > 512) bytes += (kv.second.size + 4095) / 4096 * 4096;   // small files inline
            }
        } else {
            for (auto& kv : _index)
                if (!kv.second.dir) bytes += 256 + (kv.second.size + 251) / 252 * 256;   // an index page, then 252 bytes a page
        }

        return bytes;
    }

    size_t total() const { return _littlefs ? kPartition : kPartition / 256 * 252 * 91 / 100; }   // SPIFFS keeps spare pages

private:
    bool _littlefs;
    bool _mounted = false;
    std::string _base;
    int _maxOpen = 10, _open = 0;
    std::map<std::string, Entry> _index;
};

struct FileState {
    Volume* v = nullptr;
    std::string path;
    std::string name;
    bool dir = false, readable = false, writable = false, append = false, dirty = false, open = true;
    std::vector<uint8_t> data;
    size_t pos = 0;
    uint32_t mtime = 0;
    std::vector<std::string> children;
    size_t next = 0;

    void flush() {
        if (!open || !dirty || dir) return;
        rw::flash_write(Volume::key(path).c_str(), data.data(), (int)data.size());
        auto& e = v->index()[path];
        e.dir = false;
        e.size = (uint32_t)data.size();
        e.mtime = mtime = (uint32_t)rw::wall_clock();
        v->saveIndex();
        dirty = false;
    }

    void close() {
        if (!open) return;
        flush();
        open = false;
        if (v->openCount() > 0) v->openCount()--;
    }

    ~FileState() { close(); }
};

namespace {
Volume g_littlefs(true);
Volume g_spiffs(false);

void log_open_error(const Volume* v, const char* path, const char* why) {
    rw::log(RW_LOG_ERROR, "[%6lu][E][vfs_api.cpp:105] open(): %s%s %s", (unsigned long)(rw::uptime_ns() / 1000000ull), v->base(), path, why);
}

std::vector<std::string> children_of(Volume* v, const std::string& dir) {
    std::vector<std::string> out;
    for (auto& kv : v->index()) {
        if (kv.first == dir || kv.first == "/") continue;
        if (v->littlefs() ? Volume::parent(kv.first) == dir : dir == "/") out.push_back(kv.first);
    }

    return out;
}
}  // namespace

// ------------------------------------------------------------------ File

size_t File::write(const uint8_t* buf, size_t size) {
    if (!_s || !_s->open || !_s->writable || _s->dir || (!buf && size)) return 0;
    if (_s->append) _s->pos = _s->data.size();
    size_t end = _s->pos + size;
    if (end > _s->data.size()) {
        // the partition's room, counted as the file system counts it
        size_t was = _s->data.size(), grow = end - was;
        if (_s->v->used() + grow > _s->v->total()) return 0;
        _s->data.resize(end);
    }

    memcpy(_s->data.data() + _s->pos, buf, size);
    _s->pos = end;
    _s->dirty = true;
    rw::charge(rw::cost(200.0 + 20.0 * (double)size));
    return size;
}

int File::available() { return _s && _s->open && _s->readable && !_s->dir ? (int)(_s->data.size() - _s->pos) : 0; }

int File::read() {
    if (available() <= 0) return -1;
    rw::charge(rw::cost(100.0));
    return _s->data[_s->pos++];
}

int File::peek() { return available() > 0 ? _s->data[_s->pos] : -1; }

size_t File::read(uint8_t* buf, size_t size) {
    int left = available();
    if (left <= 0 || !buf) return 0;
    size_t n = size < (size_t)left ? size : (size_t)left;
    memcpy(buf, _s->data.data() + _s->pos, n);
    _s->pos += n;
    rw::charge(rw::cost(200.0 + 10.0 * (double)n));
    return n;
}

void File::flush() {
    if (_s) _s->flush();
}

bool File::seek(uint32_t pos, SeekMode mode) {
    if (!_s || !_s->open || _s->dir) return false;
    long long to = mode == SeekSet ? (long long)pos : mode == SeekCur ? (long long)_s->pos + pos : (long long)_s->data.size() + pos;
    if (to < 0 || to > (long long)_s->data.size()) return false;
    _s->pos = (size_t)to;
    return true;
}

size_t File::position() const { return _s && _s->open ? _s->pos : 0; }
size_t File::size() const { return _s && _s->open ? _s->data.size() : 0; }

void File::close() {
    if (_s) _s->close();
}

File::operator bool() const { return _s && _s->open; }
time_t File::getLastWrite() { return _s ? (time_t)_s->mtime : 0; }
const char* File::path() const { return _s ? _s->path.c_str() : nullptr; }
const char* File::name() const { return _s ? _s->name.c_str() : nullptr; }
boolean File::isDirectory(void) { return _s && _s->open && _s->dir; }

File File::openNextFile(const char* mode) {
    if (!_s || !_s->dir || _s->next >= _s->children.size()) return File();
    std::string child = _s->children[_s->next++];
    FS fs(_s->v);
    return fs.open(child.c_str(), mode);
}

String File::getNextFileName(void) {
    if (!_s || !_s->dir || _s->next >= _s->children.size()) return String();
    return String(_s->children[_s->next++].c_str());
}

String File::getNextFileName(bool* isDir) {
    if (!_s || !_s->dir || _s->next >= _s->children.size()) return String();
    const std::string& child = _s->children[_s->next++];
    if (isDir) {
        auto it = _s->v->index().find(child);
        *isDir = it != _s->v->index().end() && it->second.dir;
    }

    return String(child.c_str());
}

void File::rewindDirectory(void) {
    if (_s && _s->dir) {
        _s->children = children_of(_s->v, _s->path);
        _s->next = 0;
    }
}

// ------------------------------------------------------------------ FS

File FS::open(const char* path, const char* mode, const bool create) {
    std::string p;
    if (!_v || !_v->mounted()) {
        rw::log(RW_LOG_ERROR, "[%6lu][E][vfs_api.cpp:24] open(): File system is not mounted", (unsigned long)(rw::uptime_ns() / 1000000ull));
        return File();
    }

    if (!_v->normal(path, p)) {
        log_open_error(_v, path ? path : "", "is not a valid path or its name is too long");
        return File();
    }

    if (!mode || !*mode) mode = FILE_READ;
    bool plus = strchr(mode, '+') != nullptr;
    auto& index = _v->index();
    auto it = index.find(p);
    bool exists = it != index.end() || (_v->littlefs() && p == "/") || (!_v->littlefs() && p == "/");
    bool isDir = (p == "/") || (it != index.end() && it->second.dir);

    if (isDir) {
        if (mode[0] != 'r') {
            log_open_error(_v, p.c_str(), "is a directory");
            return File();
        }

        auto s = std::make_shared<FileState>();
        s->v = _v;
        s->path = p;
        s->name = p == "/" ? std::string("/") : p.substr(p.rfind('/') + 1);
        s->dir = true;
        s->readable = true;
        s->children = children_of(_v, p);
        s->mtime = it != index.end() ? it->second.mtime : 0;
        _v->openCount()++;
        return File(s);
    }

    if (mode[0] == 'r' && !exists) {
        log_open_error(_v, p.c_str(), "does not exist, no permits for creation");
        return File();
    }

    if (mode[0] != 'r' && _v->littlefs()) {
        std::string dir = Volume::parent(p);
        if (!index.count(dir)) {
            if (!create) {
                rw::log(RW_LOG_ERROR, "[%6lu][E][vfs_api.cpp:332] VFSFileImpl(): fopen(%s%s) failed", (unsigned long)(rw::uptime_ns() / 1000000ull), _v->base(), p.c_str());
                return File();
            }

            // open(..., create = true) makes the folders on the way
            for (size_t at = 1; at < p.size(); at = p.find('/', at) + 1) {
                size_t slash = p.find('/', at);
                if (slash == std::string::npos) break;
                std::string d = p.substr(0, slash);
                if (!index.count(d)) index[d] = Entry{true, 0, (uint32_t)rw::wall_clock()};
            }
        }
    }

    if (_v->openCount() >= _v->maxOpen()) {
        log_open_error(_v, p.c_str(), "failed: too many files open");
        return File();
    }

    auto s = std::make_shared<FileState>();
    s->v = _v;
    s->path = p;
    s->name = p.substr(p.rfind('/') + 1);
    s->readable = mode[0] == 'r' || plus;
    s->writable = mode[0] != 'r' || plus;
    s->append = mode[0] == 'a';
    if (exists && mode[0] != 'w') {
        std::string k = Volume::key(p);
        int n = rw::flash_read(k.c_str(), nullptr, 0);
        if (n > 0) {
            s->data.resize((size_t)n);
            rw::flash_read(k.c_str(), s->data.data(), n);
            rw::charge(rw::cost(10.0 * n));
        }

        s->mtime = it != index.end() ? it->second.mtime : 0;
    }

    if (mode[0] == 'w' || !exists) {
        s->dirty = true;   // created or emptied: its bytes on the flash when it is closed
        s->mtime = (uint32_t)rw::wall_clock();
        if (!exists) {
            index[p] = Entry{false, 0, s->mtime};   // there at once, as the file system creates it on open
            _v->saveIndex();
        }
    }

    if (s->append) s->pos = s->data.size();
    _v->openCount()++;
    return File(s);
}

bool FS::exists(const char* path) {
    std::string p;
    if (!_v || !_v->mounted() || !_v->normal(path, p)) return false;
    return p == "/" || _v->index().count(p) > 0;
}

bool FS::remove(const char* path) {
    std::string p;
    if (!_v || !_v->mounted() || !_v->normal(path, p)) return false;
    auto it = _v->index().find(p);
    if (it == _v->index().end() || it->second.dir) return false;
    rw::flash_erase(Volume::key(p).c_str());
    _v->index().erase(it);
    _v->saveIndex();
    return true;
}

bool FS::rename(const char* pathFrom, const char* pathTo) {
    std::string from, to;
    if (!_v || !_v->mounted() || !_v->normal(pathFrom, from) || !_v->normal(pathTo, to)) return false;
    auto& index = _v->index();
    auto it = index.find(from);
    if (it == index.end() || index.count(to)) return false;
    if (_v->littlefs() && !index.count(Volume::parent(to))) return false;
    std::vector<std::pair<std::string, Entry>> moved;
    for (auto& kv : index)
        if (kv.first == from || (it->second.dir && kv.first.compare(0, from.size() + 1, from + "/") == 0)) moved.push_back(kv);
    for (auto& m : moved) {
        std::string target = to + m.first.substr(from.size());
        if (!m.second.dir) {
            std::string a = Volume::key(m.first), b = Volume::key(target);
            int n = rw::flash_read(a.c_str(), nullptr, 0);
            std::vector<uint8_t> data(n > 0 ? (size_t)n : 0);
            if (n > 0) rw::flash_read(a.c_str(), data.data(), n);
            rw::flash_write(b.c_str(), data.data(), (int)data.size());
            rw::flash_erase(a.c_str());
        }

        index.erase(m.first);
        index[target] = m.second;
    }

    _v->saveIndex();
    return true;
}

bool FS::mkdir(const char* path) {
    std::string p;
    if (!_v || !_v->mounted() || !_v->littlefs() || !_v->normal(path, p)) return false;   // SPIFFS has no directories
    auto& index = _v->index();
    if (index.count(p)) return index[p].dir;
    if (!index.count(Volume::parent(p))) return false;
    index[p] = Entry{true, 0, (uint32_t)rw::wall_clock()};
    _v->saveIndex();
    return true;
}

bool FS::rmdir(const char* path) {
    std::string p;
    if (!_v || !_v->mounted() || !_v->littlefs() || !_v->normal(path, p) || p == "/") return false;
    auto it = _v->index().find(p);
    if (it == _v->index().end() || !it->second.dir || !children_of(_v, p).empty()) return false;
    _v->index().erase(it);
    _v->saveIndex();
    return true;
}

const char* FS::mountpoint() { return _v && _v->mounted() ? _v->base() : nullptr; }

// ------------------------------------------------------------------ LittleFS, SPIFFS

LittleFSFS::LittleFSFS() : FS(&g_littlefs) {}
bool LittleFSFS::begin(bool formatOnFail, const char* basePath, uint8_t maxOpenFiles, const char*) { return _v->mount(formatOnFail, basePath, maxOpenFiles); }
bool LittleFSFS::format() {
    bool was = _v->mounted();
    std::string base = _v->base();
    _v->unmount();
    _v->formatPartition();
    return was ? _v->mount(false, base.c_str(), _v->maxOpen()) : true;
}
size_t LittleFSFS::totalBytes() { return _v->total(); }
size_t LittleFSFS::usedBytes() { return _v->used(); }
void LittleFSFS::end() { _v->unmount(); }

SPIFFSFS::SPIFFSFS() : FS(&g_spiffs) {}
bool SPIFFSFS::begin(bool formatOnFail, const char* basePath, uint8_t maxOpenFiles, const char*) { return _v->mount(formatOnFail, basePath, maxOpenFiles); }
bool SPIFFSFS::format() {
    bool was = _v->mounted();
    std::string base = _v->base();
    _v->unmount();
    _v->formatPartition();
    return was ? _v->mount(false, base.c_str(), _v->maxOpen()) : true;
}
size_t SPIFFSFS::totalBytes() { return _v->total(); }
size_t SPIFFSFS::usedBytes() { return _v->used(); }
void SPIFFSFS::end() { _v->unmount(); }

}  // namespace fs

fs::LittleFSFS LittleFS;
fs::SPIFFSFS SPIFFS;
