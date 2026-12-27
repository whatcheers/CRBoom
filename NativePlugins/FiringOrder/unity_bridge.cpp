// Native Unity bridge for Meenic's MIT-licensed firing-order physical engine simulator.
// Builds as Assets/Plugins/x86_64/FiringOrderUnity.dll (static CRT /MT, zero external deps).

#define FIRING_ORDER_NO_APP
#include "firing-order.cpp"

#include <array>
#include <atomic>
#include <cmath>
#include <cstring>
#include <memory>
#include <mutex>
#include <vector>

#if defined(_WIN32)
#define FO_EXPORT extern "C" __declspec(dllexport)
#else
#define FO_EXPORT extern "C" __attribute__((visibility("default")))
#endif

namespace {

constexpr int kNumPresets = 7;
constexpr int kInternalRate = RATE; // 48000 Hz output from Studio::render
constexpr float kDefaultLevelControl = 0.88f;
constexpr float kTargetRms = 0.20f; // -14.0 dBFS, matches CRBoom engine/tire mix

enum PresetId : int {
    CR_SUBARU_GC8   = 0,
    CR_TRUCK_V8     = 1,
    CR_MUSCLE_V8    = 2,
    CR_STREET_I4    = 3,
    CR_TRUCK_DIESEL = 4,
    CR_OLD_JEEP     = 5,
    CR_AUDI_I5      = 6
};

inline float softLimit(float x) {
    const float a = std::fabs(x);
    if (a <= 0.85f) return x;
    const float y = 0.85f + 0.10f * std::tanh((a - 0.85f) / 0.10f);
    return x < 0.0f ? -y : y;
}

std::vector<EngineSpec> buildCRBoomPresets() {
    std::vector<EngineSpec> list(kNumPresets);

    // Subaru GC8 uses the street Boxer Four Turbo tune.
    {
        EngineSpec& s = list[CR_SUBARU_GC8];
        s.name = "CR Subaru GC8";
        s.blurb = "2.5 L turbo boxer-4, paired UEL headers, street exhaust";
        s.reductionStart = true; s.startFlare = 0.5; s.startOpen = 1;
        s.caseLevel = 0.04; s.starterDecay = 20; s.startLoud = 1.0;
        // Each pair shares a secondary pipe before the Y junction.
        s.cyl = layout(even(4), {0, 0, 1, 1}, {0.50, 0.58, 1.35, 1.48});
        s.litres = 2.5; s.boreStroke = 1.26; s.compression = 8.4; s.idle = 850; s.redline = 7000; s.inertia = 0.15;
        s.burnVar = 0.06; s.headerDia = 0.044;
        s.crossAfter = 0; s.crossMix = 1;
        s.exhaust = {{0.28, 0.051, 8500, 0.98}, {0.16, 0.055, 5000, 0.86}, {1.7, 0.080, 7500, 0.97},
                     {0.32, 0.120, 4100, 0.96}, {0.5, 0.076, 7500, 0.97}};
        s.steep = 1.0; s.crackle = 0.25; s.exNoise = 0.55; s.idleHiss = 0.25;
        s.startHiss = 0.45; s.intakeHiss = 0.4; s.turboHiss = 0.35;
        s.blown = Blown::Turbo; s.boostBar = 1.05; s.spool = 1.0; s.bov = Valve::BlowOff; s.whistle = 0.55;
        s.inLevel = 0.35; s.mass = 1450; s.vmax = 250; s.gears = 6;
        s.grip = 1.05;                             // all-wheel drive
        s.squeal = 0.0; // Unity handles tyre audio.
    }

    // 1: Normal 5.3 L American Cross-Plane 90-deg V8 Pickup Truck
    {
        EngineSpec& s = list[CR_TRUCK_V8];
        s.name = "CR Truck V8";
        s.blurb = "5.3 L cross-plane V8, stock Y-pipe, deep truck muffler";
        s.cyl = layout(even(8), {0, 1, 1, 0, 1, 0, 0, 1},
                       {0.50, 0.58, 0.46, 0.64, 0.52, 0.48, 0.66, 0.54});
        s.litres = 5.3;
        s.boreStroke = 1.04;
        s.compression = 9.9;
        s.idle = 650;
        s.redline = 5600;
        s.inertia = 0.44;
        s.evo = 122; s.evc = 380; s.ivo = 342; s.ivc = 594;
        s.burnVar = 0.055;
        s.headerDia = 0.044;
        s.exhaust = {
            {1.40, 0.068, 7000, 0.97},
            {1.20, 0.068, 6000, 0.96},
            {0.58, 0.175, 2150, 0.91},
            {0.90, 0.068, 6500, 0.96}
        };
        s.crossAfter = 0;
        s.crossMix = 0.72;
        s.steep = 0.50;
        s.exNoise = 0.35;
        s.idleHiss = 0.25;
        s.puffs = 0.25;
        s.airHz = 4500;
        s.deep = 1.25;
        s.crackle = 0.04;
        s.blown = Blown::None;
        s.mechLevel = 0.10;
        s.inLevel = 0.32;
        s.squeal = 0.0;
    }

    // 2: 6.2 L Muscle Cross-Plane V8 (X-pipe, street mufflers)
    {
        EngineSpec& s = list[CR_MUSCLE_V8];
        s.name = "CR Muscle V8";
        s.blurb = "6.2 L cross-plane V8, X-pipe, street mufflers";
        s.cyl = layout(even(8), {0, 1, 1, 0, 1, 0, 0, 1},
                       {0.62, 0.78, 0.55, 0.85, 0.70, 0.60, 0.90, 0.66});
        s.litres = 6.2;
        s.boreStroke = 1.12;
        s.compression = 10.7;
        s.idle = 680;
        s.redline = 7000;
        s.inertia = 0.38;
        s.evo = 118; s.evc = 384; s.ivo = 338; s.ivc = 598;
        s.burnVar = 0.05;
        s.headerDia = 0.046;
        s.exhaust = {
            {1.30, 0.070, 8000, 0.97},
            {0.90, 0.068, 7000, 0.97},
            {0.50, 0.150, 2600, 0.93},
            {0.75, 0.066, 7000, 0.97}
        };
        s.crossAfter = 0;
        s.crossMix = 0.45;
        s.steep = 0.72;
        s.exNoise = 0.45;
        s.idleHiss = 0.30;
        s.puffs = 0.35;
        s.airHz = 6000;
        s.deep = 1.15;
        s.crackle = 0.22;
        s.blown = Blown::None;
        s.mechLevel = 0.12;
        s.inLevel = 0.30;
        s.squeal = 0.0;
    }

    // 3: Everyday 2.0 L Naturally Aspirated Inline-4 Sedan
    {
        EngineSpec& s = list[CR_STREET_I4];
        s.name = "CR Street I4";
        s.blurb = "2.0 L NA inline-4, quiet street exhaust";
        s.cyl = layout(even(4), {0}, {0.54, 0.57, 0.55, 0.59});
        s.litres = 2.0;
        s.boreStroke = 1.0;
        s.compression = 10.5;
        s.idle = 760;
        s.redline = 6600;
        s.inertia = 0.13;
        s.burnVar = 0.03;
        s.headerDia = 0.040;
        s.exhaust = {
            {1.80, 0.056, 7000, 0.97},
            {0.55, 0.165, 2200, 0.91},
            {0.45, 0.054, 7000, 0.96}
        };
        s.steep = 0.30;
        s.exNoise = 0.22;
        s.idleHiss = 0.15;
        s.puffs = 0.15;
        s.airHz = 4200;
        s.deep = 1.05;
        s.crackle = 0.0;
        s.mechLevel = 0.08;
        s.inLevel = 0.35;
        s.squeal = 0.0;
    }

    // 4: 6.7 L Turbodiesel Inline-6 Utility/Work Truck
    {
        EngineSpec& s = list[CR_TRUCK_DIESEL];
        s.name = "CR Truck Diesel";
        s.blurb = "6.7 L turbodiesel inline-6, knock and spool";
        s.diesel = true;
        s.cyl = layout(even(6), {0}, {0.42, 0.46, 0.50, 0.54, 0.48, 0.44});
        s.litres = 6.7;
        s.boreStroke = 0.90;
        s.compression = 17.5;
        s.idle = 660;
        s.redline = 4200;
        s.inertia = 0.65;
        s.burnVar = 0.04;
        s.headerDia = 0.050;
        s.exhaust = {
            {0.22, 0.072, 2800, 0.85},
            {2.00, 0.100, 5000, 0.96},
            {0.75, 0.210, 2200, 0.92},
            {1.20, 0.100, 5000, 0.96}
        };
        s.steep = 0.55;
        s.exNoise = 0.45;
        s.idleHiss = 0.35;
        s.puffs = 0.30;
        s.airHz = 5200;
        s.deep = 1.15;
        s.crackle = 0.0;
        s.blown = Blown::Turbo;
        s.boostBar = 1.6;
        s.spool = 1.2;
        s.whistle = 0.75;
        s.inLevel = 0.28;
        s.squeal = 0.0;
    }

    // 5: Vintage 2.4 L Rough Low-Revving Utility Jeep Inline-4
    {
        EngineSpec& s = list[CR_OLD_JEEP];
        s.name = "CR Old Jeep";
        s.blurb = "2.4 L vintage inline-4, rough idle, mechanical clatter";
        s.cyl = layout(even(4), {0}, {0.38, 0.46, 0.54, 0.42});
        s.litres = 2.4;
        s.boreStroke = 0.88;
        s.compression = 8.2;
        s.idle = 680;
        s.redline = 4600;
        s.inertia = 0.26;
        s.burnVar = 0.08;
        s.headerDia = 0.042;
        s.exhaust = {
            {1.40, 0.052, 6500, 0.96},
            {0.38, 0.125, 2800, 0.93},
            {0.35, 0.050, 7000, 0.96}
        };
        s.steep = 0.58;
        s.exNoise = 0.45;
        s.idleHiss = 0.35;
        s.puffs = 0.35;
        s.airHz = 5000;
        s.deep = 1.10;
        s.crackle = 0.12;
        s.mechLevel = 0.16;
        s.inLevel = 0.35;
        s.squeal = 0.0;
    }

    // Keep the upstream sound intact even when the studio preset order changes.
    for (const auto& spec : makeEngines()) {
        if (spec.name == "Rally Five-cylinder") {
            list[CR_AUDI_I5] = spec;
            break;
        }
    }
    return list;
}

const std::vector<EngineSpec>& getPresets() {
    static const std::vector<EngineSpec> presets = buildCRBoomPresets();
    return presets;
}

struct CachedPreset {
    std::unique_ptr<Engine> engine;
    float normGain = 1.0f;
};

std::mutex g_tmplMtx;
std::array<CachedPreset, kNumPresets> g_templates;

const CachedPreset& getOrBuildTemplate(int presetId) {
    if (presetId < 0 || presetId >= kNumPresets) presetId = 0;
    std::lock_guard<std::mutex> lk(g_tmplMtx);
    CachedPreset& slot = g_templates[presetId];
    if (!slot.engine) {
        const auto& spec = getPresets()[presetId];
        auto eng = std::make_unique<Engine>(spec, true, 0u);
        eng->warmStart();
        // Run 0.35s of free idle so idleTrim settles to equilibrium before snapshotting.
        const int settleSteps = static_cast<int>(SR * 0.35);
        for (int i = 0; i < settleSteps; ++i) {
            double a, b, c, d;
            eng->step(a, b, c, d);
        }

        // Measure post-Studio loudness at mid-cruise RPM/load so every preset shares the same target RMS.
        Engine probe(*eng);
        Studio probeStudio;
        probeStudio.volume.store(0.85);
        probeStudio.levelControl.store(kDefaultLevelControl);
        probeStudio.mic.store(0);
        const double probeRpm = spec.idle + 0.45 * (spec.redline - spec.idle);
        constexpr int chunk = 256;
        float buf[chunk * 2];
        const int warmFrames = static_cast<int>(kInternalRate * 0.6);
        const int measFrames = static_cast<int>(kInternalRate * 0.6);
        for (int done = 0; done < warmFrames; done += chunk) {
            probe.hold(probeRpm, 0.55, false, true, 0.03);
            probeStudio.render(probe, buf, chunk);
        }
        double sumSq = 0.0;
        int samples = 0;
        for (int done = 0; done < measFrames; done += chunk) {
            probe.hold(probeRpm, 0.55, false, true, 0.03);
            probeStudio.render(probe, buf, chunk);
            for (int i = 0; i < chunk * 2; ++i) {
                sumSq += static_cast<double>(buf[i]) * static_cast<double>(buf[i]);
                samples++;
            }
        }
        const float measuredRms = static_cast<float>(std::sqrt(sumSq / (samples > 0 ? samples : 1)));
        float norm = kTargetRms / (measuredRms + 1e-6f);
        if (norm < 0.35f) norm = 0.35f;
        if (norm > 3.0f) norm = 3.0f;

        slot.engine = std::move(eng);
        slot.normGain = norm;
    }
    return slot;
}

struct FoInstance {
    Engine engine;
    Studio studio;
    int outSampleRate = kInternalRate;
    float normGain = 1.0f;

    // Lock-free atomic control inputs written from Unity main thread.
    std::atomic<float> rpm{820.0f};
    std::atomic<float> throttle{0.0f};
    std::atomic<int>   sparkCut{0};
    std::atomic<int>   ignition{1};
    std::atomic<float> glideSec{0.025f};
    std::atomic<int>   mic{0};
    std::atomic<float> levelControl{kDefaultLevelControl};
    float levelCeiling = 1.0f;
    float voiceTrim = 1.0f;
    std::atomic<float> gain{0.0f};
    std::atomic<float> pendingClick{0.0f};
    std::atomic<int>   needWarmStart{0};

    // Audio-thread-only state.
    float curGain = 0.0f;
    float tmp[256 * 2]{};
    // Streaming linear resampler for non-48 kHz devices.
    float rsPrevL = 0.0f, rsPrevR = 0.0f;
    float rsCurL = 0.0f, rsCurR = 0.0f;
    double rsPos = 1.0;

    // Protects destruction against concurrent fo_render (audio thread uses try_to_lock).
    std::mutex destroyMtx;

    FoInstance(const CachedPreset& tmpl, unsigned int seed, int sr)
        : engine(*tmpl.engine), outSampleRate(sr > 8000 ? sr : kInternalRate), normGain(tmpl.normGain) {
        (void)seed;
        engine.warmStart();
        studio.volume.store(0.85);
        studio.levelControl.store(kDefaultLevelControl);
        studio.mic.store(0);
        rpm.store(static_cast<float>(engine.spec.idle));
    }

    void renderChunk48k(int frames, float* outStereo) {
        studio.render(engine, outStereo, frames);
    }

    void renderResampled(int outFrames, float* outInterleaved, int channels) {
        if (outSampleRate == kInternalRate) {
            int done = 0;
            while (done < outFrames) {
                int chunk = outFrames - done;
                if (chunk > 256) chunk = 256;
                renderChunk48k(chunk, tmp);
                float targetGain = gain.load(std::memory_order_relaxed);
                float gStep = (outFrames > 0) ? (targetGain - curGain) / static_cast<float>(outFrames) : 0.0f;
                for (int i = 0; i < chunk; ++i) {
                    curGain += gStep;
                    float g = curGain * normGain;
                    float L = softLimit(tmp[2 * i] * g);
                    float R = softLimit(tmp[2 * i + 1] * g);
                    float* dst = outInterleaved + (done + i) * channels;
                    if (channels == 1) {
                        dst[0] = 0.5f * (L + R);
                    } else {
                        dst[0] = L;
                        dst[1] = R;
                        for (int c = 2; c < channels; ++c) dst[c] = 0.0f;
                    }
                }
                done += chunk;
            }
            return;
        }

        // Streaming linear resampler from 48 kHz -> outSampleRate
        const double step = static_cast<double>(kInternalRate) / static_cast<double>(outSampleRate);
        float targetGain = gain.load(std::memory_order_relaxed);
        float gStep = (outFrames > 0) ? (targetGain - curGain) / static_cast<float>(outFrames) : 0.0f;
        for (int i = 0; i < outFrames; ++i) {
            while (rsPos >= 1.0) {
                rsPos -= 1.0;
                rsPrevL = rsCurL;
                rsPrevR = rsCurR;
                float pair[2];
                renderChunk48k(1, pair);
                rsCurL = pair[0];
                rsCurR = pair[1];
            }
            float t = static_cast<float>(rsPos);
            curGain += gStep;
            float g = curGain * normGain;
            float L = softLimit((rsPrevL + (rsCurL - rsPrevL) * t) * g);
            float R = softLimit((rsPrevR + (rsCurR - rsPrevR) * t) * g);
            rsPos += step;
            float* dst = outInterleaved + i * channels;
            if (channels == 1) {
                dst[0] = 0.5f * (L + R);
            } else {
                dst[0] = L;
                dst[1] = R;
                for (int c = 2; c < channels; ++c) dst[c] = 0.0f;
            }
        }
    }
};

} // namespace

FO_EXPORT int fo_api_version(void) {
    return 1;
}

FO_EXPORT int fo_has_rally_five(void) {
    return getPresets()[CR_AUDI_I5].name == "Rally Five-cylinder";
}

FO_EXPORT void fo_prewarm_preset(int presetId) {
    (void)getOrBuildTemplate(presetId);
}

FO_EXPORT float fo_get_norm_gain(int presetId) {
    return getOrBuildTemplate(presetId).normGain;
}

FO_EXPORT void* fo_create(int presetId, unsigned int seed, int outSampleRate) {
    if (presetId < 0 || presetId >= kNumPresets) presetId = 0;
    const CachedPreset& tmpl = getOrBuildTemplate(presetId);
    auto* inst = new FoInstance(tmpl, seed, outSampleRate);
    if (presetId == CR_SUBARU_GC8) {
        inst->levelCeiling = 0.88f;
        inst->voiceTrim = 0.80f;
    }
    return inst;
}

FO_EXPORT void fo_destroy(void* handle) {
    if (!handle) return;
    auto* inst = static_cast<FoInstance*>(handle);
    {
        std::lock_guard<std::mutex> lk(inst->destroyMtx);
    }
    delete inst;
}

FO_EXPORT void fo_warm_start(void* handle) {
    if (!handle) return;
    auto* inst = static_cast<FoInstance*>(handle);
    inst->needWarmStart.store(1, std::memory_order_release);
}

FO_EXPORT void fo_set_state(void* handle, float rpm, float throttle, int sparkCut,
                            int ignition, float glideSec, int mic,
                            float levelControl, float gain) {
    if (!handle) return;
    auto* inst = static_cast<FoInstance*>(handle);
    inst->rpm.store(rpm, std::memory_order_relaxed);
    inst->throttle.store(throttle, std::memory_order_relaxed);
    inst->sparkCut.store(sparkCut ? 1 : 0, std::memory_order_relaxed);
    inst->ignition.store(ignition ? 1 : 0, std::memory_order_relaxed);
    inst->glideSec.store(glideSec, std::memory_order_relaxed);
    inst->mic.store(mic < 0 ? 0 : (mic > 2 ? 2 : mic), std::memory_order_relaxed);
    inst->levelControl.store(std::min(levelControl, inst->levelCeiling), std::memory_order_relaxed);
    inst->gain.store(gain * inst->voiceTrim, std::memory_order_relaxed);
}

FO_EXPORT void fo_shift_click(void* handle, float strength) {
    if (!handle) return;
    auto* inst = static_cast<FoInstance*>(handle);
    inst->pendingClick.store(strength, std::memory_order_release);
}

FO_EXPORT void fo_render(void* handle, float* interleaved, int frames, int channels) {
    if (!interleaved || frames <= 0 || channels <= 0) return;
    flushDenormals();
    if (!handle) {
        std::memset(interleaved, 0, static_cast<size_t>(frames) * channels * sizeof(float));
        return;
    }
    auto* inst = static_cast<FoInstance*>(handle);
    std::unique_lock<std::mutex> lk(inst->destroyMtx, std::try_to_lock);
    if (!lk.owns_lock()) {
        std::memset(interleaved, 0, static_cast<size_t>(frames) * channels * sizeof(float));
        return;
    }

    if (inst->needWarmStart.exchange(0, std::memory_order_acq_rel)) {
        inst->engine.warmStart();
        inst->studio.forget();
    }

    float r = inst->rpm.load(std::memory_order_relaxed);
    float th = inst->throttle.load(std::memory_order_relaxed);
    bool cut = inst->sparkCut.load(std::memory_order_relaxed) != 0;
    bool ign = inst->ignition.load(std::memory_order_relaxed) != 0;
    float gl = inst->glideSec.load(std::memory_order_relaxed);
    int m = inst->mic.load(std::memory_order_relaxed);
    float lc = inst->levelControl.load(std::memory_order_relaxed);

    inst->studio.mic.store(m, std::memory_order_relaxed);
    inst->studio.levelControl.store(lc, std::memory_order_relaxed);
    inst->engine.hold(r, th, cut, ign, gl);

    float clk = inst->pendingClick.exchange(0.0f, std::memory_order_acq_rel);
    if (clk > 0.0f) inst->engine.click(clk);

    inst->renderResampled(frames, interleaved, channels);
}
