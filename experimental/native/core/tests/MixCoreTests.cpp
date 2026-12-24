#ifdef MAYSA_CORE_AUDIT
#include <windows.h>
#include <BaseAudioProcessingObject.h>
#include <bit>
#include <cstddef>
#include <cstdint>
#pragma AVRT_CODE_BEGIN
#endif

#include "../MixCore.h"

#ifdef MAYSA_CORE_AUDIT
// Isolate the public API from the test runner for a release object symbol audit.
extern "C" void ExerciseCore(maysa::MixCore& core, unsigned rate, unsigned channels,
                             const float* mic, bool silent, const float* clip,
                             unsigned clipFrames, float gain, float* out, unsigned frames) {
    core.Reset(rate, channels);
    core.Process(mic, silent, clip, clipFrames, gain, out, frames);
}
#pragma AVRT_CODE_END
#else

#include <algorithm>
#include <array>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <limits>
#include <numbers>
#include <type_traits>
#include <vector>

namespace {
using maysa::MixCore;
static_assert(std::is_nothrow_default_constructible_v<MixCore>);
static_assert(std::is_trivially_destructible_v<MixCore>);
static_assert(std::is_trivially_copyable_v<MixCore>);
static_assert(sizeof(MixCore) <= 64);
static_assert(noexcept(MixCore{}.Reset(48000, 2)));
static_assert(noexcept(MixCore{}.Process(nullptr, false, nullptr, 0, 1, nullptr, 0)));

constexpr unsigned Rate = 48000;
constexpr float Marker = -23.5f;
constexpr float Inf = std::numeric_limits<float>::infinity();
constexpr float NaN = std::numeric_limits<float>::quiet_NaN();
constexpr float Big = std::numeric_limits<float>::max();
constexpr float Denorm = std::numeric_limits<float>::denorm_min();
using Buffer = std::vector<float>;

[[noreturn]] void Fail(const char* label, int line) {
    std::fprintf(stderr, "FAIL line %d: %s\n", line, label);
    std::exit(1);
}
#define CHECK(a) do { if (!(a)) Fail(#a, __LINE__); } while (false)

bool Identical(const float* a, const float* b, std::size_t count) {
    return std::memcmp(a, b, count * sizeof(float)) == 0;
}
bool Near(double x, double y, double epsilon = 0.000002) {
    return std::abs(x - y) < epsilon;
}
bool Bounded(float value) {
    return std::isfinite(value) && std::abs(value) <= 1.0f;
}
float Tone(unsigned i, double hz, double level, unsigned rate = Rate) {
    return static_cast<float>(level * std::sin(i * (2.0 * std::numbers::pi * hz / rate)));
}

// Includes a payload NaN, negative zero and subnormals. Inactive paths must
// leave those representations untouched, including the tail after a short clip.
constexpr std::array<float, 14> Special{
    0.0f, -0.0f, Denorm, -Denorm, -0.5f, Big, -Big, NaN, -NaN, Inf, -Inf,
    std::bit_cast<float>(std::uint32_t{0x7fc12345}),
    std::bit_cast<float>(std::uint32_t{0x7f800001}),
    std::bit_cast<float>(std::uint32_t{0xff812345})
};

void Passthrough() {
    MixCore core;
    constexpr unsigned n = 317;
    const Buffer clip(2 * n, 0.6f);
    float unchanged = Marker;
    core.Process(nullptr, true, clip.data(), n, 1, &unchanged, n);
    CHECK(unchanged == Marker);
    core.Reset(Rate, 0);
    core.Process(nullptr, true, clip.data(), n, 1, &unchanged, n);
    CHECK(unchanged == Marker);
    for (unsigned rate : {0u, 8000u, 32000u, 44100u, 48000u, 96000u}) {
        for (unsigned ch : {1u, 2u, 4u, 6u, 8u}) {
            core.Reset(rate, ch);
            const auto count = n * ch;
            Buffer mic(count);
            for (unsigned i = 0; i < count; ++i) mic[i] = Special[i % Special.size()];
            core.Process(mic.data(), false, clip.data(), n, 1, &unchanged, 0);
            CHECK(unchanged == Marker);
            core.Process(mic.data(), false, clip.data(), n, 1, nullptr, n);
            const auto bypass = [&](const float* data, unsigned size, float gain) {
                Buffer out(count + 2, Marker), same = mic;
                core.Process(mic.data(), false, data, size, gain, out.data() + 1, n);
                CHECK(Identical(mic.data(), out.data() + 1, count));
                CHECK(out.front() == Marker && out.back() == Marker);
                core.Process(same.data(), false, data, size, gain, same.data(), n);
                CHECK(Identical(mic.data(), same.data(), count));
                core.Process(same.data(), true, data, size, gain, same.data(), n);
                CHECK(std::all_of(same.begin(), same.end(), [](float v) { return v == 0; }));
            };
            bypass(nullptr, n, 1);
            bypass(clip.data(), 0, 1);
            for (float gain : {0.0f, -2.0f, NaN, Inf, -Inf}) bypass(clip.data(), n, gain);
            if ((rate != Rate && rate != 44100u) || ch > 2) bypass(clip.data(), n, 1);
        }
    }
    std::puts("PASS exact bypass for inactive clips, bad gain, missing buffers and unsupported formats");
}

void ShortBlocks(unsigned rate) {
    constexpr unsigned n = 193;
    for (unsigned ch : {1u, 2u}) {
        for (unsigned active = 1; active <= n; ++active) {
            MixCore core;
            core.Reset(rate, ch);
            Buffer mic(n * ch), clip(active * 2, 0.25f), out(mic.size() + 2, Marker);
            for (unsigned i = 0; i < n * ch; ++i) mic[i] = Special[i % Special.size()];
            core.Process(mic.data(), false, clip.data(), active, 0.8f, out.data() + 1, n);
            CHECK(out.front() == Marker && out.back() == Marker);
            for (unsigned i = 0; i < active * ch; ++i) CHECK(Bounded(out[i + 1]));
            CHECK(Identical(out.data() + 1 + active * ch, mic.data() + active * ch, (n - active) * ch));
            core.Reset(rate, ch);
            core.Process(mic.data(), false, clip.data(), active, 0.8f, mic.data(), n);
            CHECK(Identical(out.data() + 1, mic.data(), mic.size()));
            core.Process(mic.data(), true, clip.data(), active, 0.8f, mic.data(), n);
            for (unsigned i = 0; i < n * ch; ++i) CHECK(Near(mic[i], i < active * ch ? 0.2 : 0));
            core.Process(nullptr, true, clip.data(), active, 0.8f, out.data() + 1, n);
            CHECK(Identical(out.data() + 1, mic.data(), mic.size()));
            // The smaller of frames and clipFrames always bounds the reads.
            core.Process(nullptr, true, clip.data(), 0xffffffffu, 0.8f, out.data() + 1, active);
            CHECK(out.front() == Marker && out.back() == Marker);
        }
    }
    std::puts("PASS 386 partial-block lengths, in-place and separate buffers, exact tails and silent input");
}

void LevelsAndCorruption() {
    MixCore core;
    core.Reset(Rate, 2);
    for (int m = -100; m <= 100; ++m) {
        const float mic = m / 100.0f;
        float last = -1.0f;
        for (int c = -500; c <= 500; ++c) {
            const float clip = c / 500.0f;
            const float in[]{mic, -mic}, stereo[]{clip, -clip};
            float out[2]{};
            core.Process(in, false, stereo, 1, 1.5f, out, 1);
            CHECK(Bounded(out[0]) && Bounded(out[1]));
            CHECK(Near(out[0], -out[1]));
            CHECK(out[0] + 0.000001f >= last);
            CHECK(clip >= 0.0f ? out[0] >= mic : out[0] <= mic);
            if (std::abs(mic) + std::abs(1.5f * clip) < 0.88f)
                CHECK(Near(out[0], mic + clip * 1.5f));
            last = out[0];
        }
    }
    for (unsigned ch : {1u, 2u}) {
        for (float m : Special) for (float l : Special) for (float r : Special) {
            const float mic[]{m, -m}, clip[]{l, r};
            float out[2]{};
            core.Reset(Rate, ch);
            core.Process(mic, false, clip, 1, Big, out, 1);
            CHECK(Bounded(out[0]) && Bounded(out[1]));
        }
        float out[2]{};
        const float clip[]{0.4f, 0.4f};
        core.Reset(Rate, ch);
        core.Process(nullptr, true, clip, 1, Big, out, 1);
        CHECK(Near(out[0], 0.6));
    }
    std::puts("PASS 201201 level combinations, voice priority, odd symmetry, monotonic knee and non-finite inputs");
}

void DownmixAndImage(unsigned rate) {
    constexpr unsigned n = 2400;
    for (const auto& pair : {std::array{1.f, 1.f}, std::array{1.f, 0.f},
                              std::array{0.f, 1.f}, std::array{1.f, -1.f},
                              std::array{1.f, -0.95f}, std::array{0.6f, 1.f}}) {
        Buffer src(2 * n), out(2 * n);
        for (unsigned i = 0; i < n; ++i) {
            const float y = Tone(i, 450, 0.75, rate);
            src[2 * i] = pair[0] * y;
            src[2 * i + 1] = pair[1] * y;
        }
        MixCore core;
        core.Reset(rate, 1);
        core.Process(nullptr, true, src.data(), n, 1, out.data(), n);
        const double mono = pair[0] == 0.6f ? 0.8 : 1.0;
        for (unsigned i = 0; i < n; ++i) CHECK(Near(out[i], Tone(i, 450, 0.75, rate) * mono));
        core.Reset(rate, 2);
        core.Process(nullptr, true, src.data(), n, 1, out.data(), n);
        CHECK(std::equal(src.begin(), src.end(), out.begin()));
    }
    std::puts("PASS dual mono, left/right pan, inverted and near-inverted channels, balanced fold and stereo separation");
}

void GainAndGate(unsigned rate) {
    MixCore core;
    core.Reset(rate, 1);
    const unsigned ramp = (rate * 3u + 500u) / 1000u;
    Buffer mic(300, 0.1f), src(600, 0.4f), out(300);
    core.Process(mic.data(), false, src.data(), 1, 0.25f, out.data(), 1);
    CHECK(Near(out[0], 0.2));
    core.Process(mic.data(), false, src.data(), 73, 1.25f, out.data(), 73);
    core.Process(mic.data(), false, src.data(), 227, 1.25f, out.data() + 73, 227);
    for (unsigned i = 0; i < 300; ++i) {
        const double target = 0.2 + 0.4 * (std::min(i + 1, ramp) / static_cast<double>(ramp));
        CHECK(Near(out[i], target, 0.000004));
    }
    // Reverse the ramp while it is in flight, preserving the current level.
    core.Process(mic.data(), false, src.data(), ramp / 2, 0.25f, out.data(), ramp / 2);
    CHECK(Near(out[ramp / 2 - 1], 0.4, 0.000004));
    core.Process(mic.data(), false, src.data(), ramp, 1.0f, out.data(), ramp);
    CHECK(Near(out[0], 0.4 + 0.1 / ramp, 0.000004));
    CHECK(Near(out[ramp - 1], 0.5));
    core.Process(mic.data(), false, src.data(), 300, 0.0f, out.data(), 300);
    CHECK(Identical(out.data(), mic.data(), 300));
    core.Process(mic.data(), false, src.data(), 300, 1.5f, out.data(), 300);
    CHECK(Near(out[0], 0.7));
    core.Process(mic.data(), false, nullptr, 0, 1, out.data(), 300);
    CHECK(Identical(out.data(), mic.data(), 300));
    std::printf("PASS initial level, %u-frame ramp across callbacks, stop, restart, no residual clip\n", ramp);
}

double Amplitude(const Buffer& signal, double hz, unsigned rate) {
    double sum = 0;
    for (unsigned i = 0; i < signal.size(); ++i) sum += signal[i] * Tone(i, hz, 1, rate);
    return 2 * sum / static_cast<double>(signal.size());
}
void Tones(unsigned rate) {
    Buffer mic(rate), clip(2 * rate), out(rate);
    for (unsigned i = 0; i < rate; ++i) {
        mic[i] = Tone(i, 310, 0.2, rate);
        clip[i * 2] = Tone(i, 820, 0.4, rate);
        clip[i * 2 + 1] = Tone(i, 1680, 0.3, rate);
    }
    MixCore core;
    core.Reset(rate, 1);
    core.Process(mic.data(), false, clip.data(), rate, 0.8f, out.data(), rate);
    const double voice = Amplitude(out, 310, rate), left = Amplitude(out, 820, rate), right = Amplitude(out, 1680, rate);
    std::printf("Measured microphone 310 Hz %.6f, clip L 820 Hz %.6f, clip R 1680 Hz %.6f\n", voice, left, right);
    CHECK(Near(voice, 0.20, 0.0004));
    CHECK(Near(left, 0.16, 0.0004));
    CHECK(Near(right, 0.12, 0.0004));
    std::puts("PASS synthetic speech and both clip frequencies in mono capture");
}

void RoutingChanges(unsigned rate) {
    MixCore core;
    core.Reset(rate, 1);
    const unsigned n = rate / 100u;
    Buffer src(2 * n), out(n), mic(n, -0.125f);
    for (unsigned trigger = 0; trigger < 100; ++trigger) {
        // A new source can start in the next callback without an idle block.
        if (trigger % 2 == 0) core.Reset(rate, 1);
        const unsigned side = trigger % 2;
        const float gain = 0.1f + trigger * 0.01f;
        for (unsigned i = 0; i < n; ++i) {
            src[2 * i + side] = 0.4f;
            src[2 * i + 1 - side] = 0;
        }
        core.Process(mic.data(), false, src.data(), n, gain, out.data(), n);
        for (float sample : out) CHECK(Near(sample, -0.125 + gain * 0.4));
        if (trigger % 2 == 0) {
            core.Process(mic.data(), false, nullptr, 0, gain, out.data(), n);
            CHECK(Identical(mic.data(), out.data(), n));
        }
    }

    // Pan from hard left to hard right inside one clip. The source remains
    // continuous in mono, including its very first sample on the other side.
    core.Reset(rate, 1);
    for (unsigned i = 0; i < n; ++i) {
        src[2 * i] = i < n / 2 ? 0.3f : 0.0f;
        src[2 * i + 1] = i < n / 2 ? 0.0f : 0.3f;
    }
    core.Process(nullptr, true, src.data(), n, 1, out.data(), n);
    for (float sample : out) CHECK(sample >= 0.15f && sample <= 0.31f);

    // A quiet source next to a much louder one should remain audible.
    src.resize(2 * rate);
    out.resize(rate);
    for (unsigned i = 0; i < rate; ++i) {
        src[2 * i] = Tone(i, 300, 0.5, rate);
        src[2 * i + 1] = Tone(i, 1600, 0.02, rate);
    }
    core.Reset(rate, 1);
    core.Process(nullptr, true, src.data(), rate, 1, out.data(), rate);
    CHECK(Amplitude(out, 300, rate) > 0.24);
    CHECK(Amplitude(out, 1600, rate) > 0.009);
    std::puts("PASS 100 rapid starts, hard-pan swaps and quiet second channel");
}

void IndependentReaders(unsigned rate) {
    const unsigned fade = (rate * 3u + 500u) / 1000u;
    for (unsigned n : {(32u * rate + 500u) / 1000u, 212u * rate / 100u}) {
        Buffer clip(2 * n);
        for (unsigned i = 0; i < n; ++i) {
            const float edge = static_cast<float>(std::min({i, n - 1 - i, fade})) / static_cast<float>(fade);
            clip[2 * i] = edge * Tone(i, 706, 0.34, rate);
            clip[2 * i + 1] = edge * Tone(i, 1006, 0.68, rate) * (i > n / 2 ? -1.0f : 1.0f);
        }
        for (unsigned ch : {1u, 2u}) {
            Buffer mic(ch * n), reference(ch * n), first(ch * n), second;
            for (unsigned i = 0; i < ch * n; ++i) mic[i] = Tone(i, 176, 0.48, rate);
            second = mic;
            MixCore baseline, sender, recorder;
            for (auto* mixer : {&baseline, &sender, &recorder}) mixer->Reset(rate, ch);
            baseline.Process(mic.data(), false, clip.data(), n, 0.8f, reference.data(), n);
            unsigned a = 0, b = 0;
            while (a < n || b < n) {
                if (a < n) {
                    const unsigned count = std::min(n - a, (a % 631u) + 1u);
                    sender.Process(mic.data() + a * ch, false, clip.data() + a * 2, count, 0.8f,
                                   first.data() + a * ch, count);
                    a += count;
                }
                if (b < n) {
                    const unsigned count = std::min(n - b, rate / 100u);
                    recorder.Process(second.data() + b * ch, false, clip.data() + b * 2, count, 0.8f,
                                     second.data() + b * ch, count);
                    b += count;
                }
            }
            CHECK(Identical(first.data(), reference.data(), n * ch));
            CHECK(Identical(second.data(), reference.data(), n * ch));
            CHECK(Near(first.front(), mic.front()));
            CHECK(Near(first.back(), mic.back()));
            CHECK(!Near(first[15 * ch], mic[15 * ch]));
            CHECK(!Near(first[(n - 15) * ch], mic[(n - 15) * ch]));
        }
    }
    std::puts("PASS 32 ms and 2.12 s, input envelopes, two independent readers and partition invariance");
}

void Simulate(unsigned channels, unsigned rate) {
    const unsigned n = rate / 100u;
    constexpr unsigned blocks = 100 * 60 * 30;
    using Clock = std::chrono::steady_clock;
    Buffer clip(n * 2), mic(n * channels), out(n * channels);
    std::vector<double> timing(blocks);
    for (unsigned i = 0; i < n * 2; ++i) clip[i] = Tone(i, 1690, 0.89, rate) + Tone(i, 4090, 0.11, rate);
    for (unsigned i = 0; i < mic.size(); ++i) mic[i] = Tone(i, 500, 0.66, rate);
    MixCore core;
    core.Reset(rate, channels);
    double total = 0;
    const auto start = Clock::now();
    for (unsigned block = 0; block < blocks; ++block) {
        const bool stopped = block % 100u == 0u;
        const bool silent = block % 113u == 0u;
        const auto gain = static_cast<float>((block / 47u) % 15u + 1u) / 10.0f;
        if (block % 103u == 0u) std::swap(clip[0], clip[1]);
        const auto before = Clock::now();
        core.Process(mic.data(), silent, stopped ? nullptr : clip.data(), n, gain, out.data(), n);
        timing[block] = std::chrono::duration<double, std::micro>(Clock::now() - before).count();
        if (stopped && !silent) CHECK(Identical(mic.data(), out.data(), mic.size()));
        for (float sample : out) {
            CHECK(Bounded(sample));
            total += sample * sample;
        }
    }
    const double seconds = std::chrono::duration<double>(Clock::now() - start).count();
    std::sort(timing.begin(), timing.end());
    CHECK(total > 1);
    std::printf("PASS accelerated 30 min DSP, %u ch, %u frames, %.3f wall seconds, "
                "10 ms block p50 %.2f us, p95 %.2f us, p99 %.2f us, max %.2f us\n",
                channels, blocks * n, seconds, timing[blocks / 2], timing[blocks * 95 / 100],
                timing[blocks * 99 / 100], timing.back());
}
} // namespace

int main(int argc, char** argv) {
    std::printf("MaysaPad MixCore %zu bytes, synthetic buffers only\n", sizeof(MixCore));
    Passthrough();
    LevelsAndCorruption();
    for (unsigned rate : {48000u, 44100u}) {
        std::printf("Capture and clip at %u Hz\n", rate);
        ShortBlocks(rate);
        DownmixAndImage(rate);
        GainAndGate(rate);
        Tones(rate);
        RoutingChanges(rate);
        IndependentReaders(rate);
        if (argc == 1 || std::strcmp(argv[1], "--quick") != 0) {
            Simulate(1, rate);
            Simulate(2, rate);
        }
    }
    std::puts("PASS MixCore");
}
#endif
