// Standalone test harness for FiringOrderUnity.dll.
// Tests all 7 presets in hold() mode, measures spawn latency & 1024-frame block render time,
// checks for NaN/Inf/silence/clipping, and saves stereo 48 kHz WAV previews.

#include <chrono>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <string>
#include <vector>

extern "C" {
int   fo_api_version(void);
int   fo_has_rally_five(void);
void  fo_prewarm_preset(int presetId);
float fo_get_norm_gain(int presetId);
void* fo_create(int presetId, unsigned int seed, int outSampleRate);
void  fo_destroy(void* handle);
void  fo_warm_start(void* handle);
void  fo_set_state(void* handle, float rpm, float throttle, int sparkCut, int ignition,
                   float glideSec, int mic, float levelControl, float gain);
void  fo_shift_click(void* handle, float strength);
void  fo_render(void* handle, float* interleaved, int frames, int channels);
}

static bool writeWavStereo16(const std::string& path, const float* data, int frames, int sr) {
    FILE* f = std::fopen(path.c_str(), "wb");
    if (!f) return false;
    uint32_t dataBytes = static_cast<uint32_t>(frames * 4);
    uint32_t riffSize = 36 + dataBytes;
    uint16_t fmt = 1, ch = 2, align = 4, bits = 16;
    uint32_t fmtSize = 16, sr32 = static_cast<uint32_t>(sr), br = static_cast<uint32_t>(sr * 4);
    std::fwrite("RIFF", 1, 4, f); std::fwrite(&riffSize, 4, 1, f);
    std::fwrite("WAVEfmt ", 1, 8, f); std::fwrite(&fmtSize, 4, 1, f);
    std::fwrite(&fmt, 2, 1, f); std::fwrite(&ch, 2, 1, f);
    std::fwrite(&sr32, 4, 1, f); std::fwrite(&br, 4, 1, f);
    std::fwrite(&align, 2, 1, f); std::fwrite(&bits, 2, 1, f);
    std::fwrite("data", 1, 4, f); std::fwrite(&dataBytes, 4, 1, f);
    for (int i = 0; i < frames * 2; ++i) {
        float v = data[i];
        if (!std::isfinite(v)) v = 0.0f;
        if (v > 1.0f) v = 1.0f;
        if (v < -1.0f) v = -1.0f;
        int16_t s = static_cast<int16_t>(std::lround(v * 32767.0f));
        std::fwrite(&s, 2, 1, f);
    }
    std::fclose(f);
    return true;
}

struct PresetInfo {
    int id;
    const char* name;
    const char* file;
    float idle;
    float redline;
};

static void scriptControls(const PresetInfo& p, float t, float& rpm, float& thr, bool& cut, bool& click) {
    cut = false;
    click = false;
    float span = p.redline - p.idle;
    if (t < 2.2f) {
        rpm = p.idle;
        thr = 0.0f;
    } else if (t < 3.4f) {
        // Neutral blip
        float u = t - 2.2f;
        if (u < 0.35f) {
            thr = 0.85f;
            rpm = p.idle + span * 0.55f * (u / 0.35f);
        } else {
            thr = 0.0f;
            rpm = p.idle + span * 0.55f * std::exp(-(u - 0.35f) * 3.8f);
        }
    } else if (t < 5.6f) {
        // 1st gear pull
        float u = (t - 3.4f) / 2.2f;
        thr = 1.0f;
        rpm = p.idle + span * (0.14f + 0.84f * u);
    } else if (t < 5.82f) {
        // 1-2 shift cut
        float u = (t - 5.6f) / 0.22f;
        thr = 0.0f;
        cut = true;
        click = (u < 0.05f);
        rpm = p.redline * 0.98f - span * 0.36f * u;
    } else if (t < 8.4f) {
        // 2nd gear pull
        float u = (t - 5.82f) / 2.58f;
        thr = 1.0f;
        rpm = (p.redline * 0.98f - span * 0.36f) + span * 0.36f * u;
    } else if (t < 10.6f) {
        // Lift-off coast down (flutter / overrun)
        float u = (t - 8.4f) / 2.2f;
        thr = 0.0f;
        rpm = p.idle + (p.redline * 0.98f - p.idle) * std::pow(1.0f - u, 1.4f);
    } else {
        rpm = p.idle;
        thr = 0.0f;
    }
}

int main(int argc, char** argv) {
    if (fo_api_version() != 1 || !fo_has_rally_five()) {
        std::fprintf(stderr, "Unexpected API version\n");
        return 1;
    }
    std::string outDir = (argc >= 2) ? argv[1] : ".";
    const int sr = 48000;
    const int block = 1024;
    const float durSec = 12.0f;
    const int totalFrames = static_cast<int>(durSec * sr);

    const PresetInfo presets[] = {
        {0, "CR_SUBARU_GC8",   "fo_cr_subaru_gc8.wav",   850.0f, 7000.0f},
        {1, "CR_TRUCK_V8",     "fo_cr_truck_v8.wav",     650.0f, 5600.0f},
        {2, "CR_MUSCLE_V8",    "fo_cr_muscle_v8.wav",    680.0f, 7000.0f},
        {3, "CR_STREET_I4",    "fo_cr_street_i4.wav",    760.0f, 6600.0f},
        {4, "CR_TRUCK_DIESEL", "fo_cr_truck_diesel.wav", 660.0f, 4200.0f},
        {5, "CR_OLD_JEEP",     "fo_cr_old_jeep.wav",     680.0f, 4600.0f},
        {6, "CR_AUDI_I5",      "fo_cr_audi_i5.wav",      1050.0f, 8000.0f},
    };

    bool allOk = true;
    for (const auto& p : presets) {
        auto t0 = std::chrono::steady_clock::now();
        fo_prewarm_preset(p.id);
        auto t1 = std::chrono::steady_clock::now();
        double warmMs = std::chrono::duration<double, std::milli>(t1 - t0).count();

        auto s0 = std::chrono::steady_clock::now();
        void* h = fo_create(p.id, 12345u + p.id, sr);
        auto s1 = std::chrono::steady_clock::now();
        double spawnMs = std::chrono::duration<double, std::milli>(s1 - s0).count();
        if (!h) {
            std::fprintf(stderr, "FAIL: fo_create(%s) returned null\n", p.name);
            return 1;
        }

        std::vector<float> buf(totalFrames * 2, 0.0f);
        double renderMsSum = 0.0;
        int blocks = 0;
        bool clicked = false;
        for (int pos = 0; pos < totalFrames; pos += block) {
            int n = totalFrames - pos;
            if (n > block) n = block;
            float t = static_cast<float>(pos) / static_cast<float>(sr);
            float rpm = p.idle, thr = 0.0f;
            bool cut = false, doClick = false;
            scriptControls(p, t, rpm, thr, cut, doClick);
            if (doClick && !clicked) { fo_shift_click(h, 8.0f); clicked = true; }
            if (!doClick) clicked = false;
            fo_set_state(h, rpm, thr, cut ? 1 : 0, 1, 0.03f, 0, 0.88f, 1.0f);

            auto r0 = std::chrono::steady_clock::now();
            fo_render(h, buf.data() + pos * 2, n, 2);
            auto r1 = std::chrono::steady_clock::now();
            if (n == block) {
                renderMsSum += std::chrono::duration<double, std::milli>(r1 - r0).count();
                blocks++;
            }
        }
        fo_destroy(h);

        bool finite = true;
        double peak = 0.0, sumSq = 0.0, idleSq = 0.0, pullSq = 0.0;
        int idleStart = static_cast<int>(0.4 * sr) * 2;
        int idleEnd = static_cast<int>(2.0 * sr) * 2;
        int pullStart = static_cast<int>(3.6 * sr) * 2;
        int pullEnd = static_cast<int>(5.4 * sr) * 2;
        for (int i = 0; i < totalFrames * 2; ++i) {
            float v = buf[i];
            if (!std::isfinite(v)) finite = false;
            double a = std::fabs(v);
            if (a > peak) peak = a;
            sumSq += v * v;
            if (i >= idleStart && i < idleEnd) idleSq += v * v;
            if (i >= pullStart && i < pullEnd) pullSq += v * v;
        }
        double rmsDb = 20.0 * std::log10(std::sqrt(sumSq / (totalFrames * 2)) + 1e-12);
        double idleDb = 20.0 * std::log10(std::sqrt(idleSq / (idleEnd - idleStart)) + 1e-12);
        double pullDb = 20.0 * std::log10(std::sqrt(pullSq / (pullEnd - pullStart)) + 1e-12);
        double peakDb = 20.0 * std::log10(peak + 1e-12);
        double avgBlockMs = blocks > 0 ? renderMsSum / blocks : 0.0;
        float normGain = fo_get_norm_gain(p.id);

        bool ok = finite && peak > 0.02 && peak <= 1.0 && idleDb > -30.0;
        if (!ok) allOk = false;

        std::string wavPath = outDir + "\\" + p.file;
        writeWavStereo16(wavPath, buf.data(), totalFrames, sr);

        std::printf("%s  %-16s norm=%.2fx warm=%6.1fms spawn=%.3fms avg1024=%.3fms(%.1f%% RT) peak=%+.2fdB rms=%+.2fdB idle=%+.2fdB pull=%+.2fdB\n",
                    ok ? "OK  " : "FAIL", p.name, normGain, warmMs, spawnMs, avgBlockMs,
                    avgBlockMs / 21.333 * 100.0, peakDb, rmsDb, idleDb, pullDb);
    }

    return allOk ? 0 : 2;
}
