#pragma once

#include <bit>
#include <cstddef>
#include <cstdint>

namespace maysa {

// One instance per capture stream. All storage belongs to the instance or the
// caller. Reset on format changes and when starting a different clip generation.
class MixCore final {
public:
    void Reset(unsigned rate, unsigned channels) noexcept {
        channels_ = channels;
        supported_ = (rate == 48000 || rate == 44100) && (channels == 1 || channels == 2);
        rampFrames_ = rate == 44100 ? 132u : 144u;
        ClearClip();
    }

    // All counts are frames. Capture and output have the negotiated channel
    // count and may be the same buffer. The clip is separate interleaved stereo
    // PCM, enveloped and rate-matched by the sender. Silent means an empty mic
    // signal. A route that forbids sending must also withhold the clip.
    void Process(const float* mic, bool micSilent, const float* stereoClip,
                 unsigned clipFrames, float gain, float* out, unsigned frames) noexcept {
        if (!out || !frames || !channels_) return;
        if (micSilent) mic = nullptr;  // A silent buffer need not contain readable data.
        const auto count = std::size_t{frames} * channels_;
        if (!supported_ || !stereoClip || !clipFrames || !Finite(gain) || gain <= 0.0f) {
            ClearClip();
            Bypass(mic, out, count);
            return;
        }

        SetGain(gain < 1.5f ? gain : 1.5f);
        const unsigned active = clipFrames < frames ? clipFrames : frames;
        for (unsigned i = 0; i < active; ++i) {
            const auto k = std::size_t{i} * 2;
            const float l = Normalized(stereoClip[k]);
            const float r = Normalized(stereoClip[k + 1]);
            const float level = NextGain();
            if (channels_ == 1) {
                out[i] = Add(mic ? mic[i] : 0.0f, Fold(l, r) * level);
            } else {
                out[k]     = Add(mic ? mic[k]     : 0.0f, l * level);
                out[k + 1] = Add(mic ? mic[k + 1] : 0.0f, r * level);
            }
        }
        if (active < frames) {
            const auto offset = std::size_t{active} * channels_;
            Bypass(mic ? mic + offset : nullptr, out + offset, count - offset);
            ClearClip();
        }
    }

private:
    // Integer inspection also works when the caller builds with /fp:fast.
    static bool Finite(float v) noexcept {
        return (std::bit_cast<std::uint32_t>(v) & 0x7f800000u) != 0x7f800000u;
    }
    static float Normalized(float v) noexcept {
        if (!Finite(v)) return 0.0f;
        if (v > 1.0f) return 1.0f;
        if (v < -1.0f) return -1.0f;
        return v;
    }
    static void Bypass(const float* mic, float* out, std::size_t count) noexcept {
        if (mic == out) return;
        // Keep the short copy inside the AVRT section. MSVC otherwise turns
        // these loops into calls to out-of-line memcpy and memset helpers.
        volatile float* destination = out;
        if (mic) {
            for (std::size_t i = 0; i < count; ++i) destination[i] = mic[i];
        } else {
            for (std::size_t i = 0; i < count; ++i) destination[i] = 0.0f;
        }
    }

    // Only compress the contribution of the clip. For a given microphone
    // sample, the available headroom depends on the sign of the added sound.
    // The rational knee matches the linear part in both value and slope.
    static float Add(float micSample, float clip) noexcept {
        const float mic = Normalized(micSample);
        if (clip == 0.0f) return mic;
        const bool positive = clip > 0.0f;
        const float room = positive ? 1.0f - mic : 1.0f + mic;
        const float size = positive ? clip : -clip;
        if (size <= 0.9f * room) return mic + clip;
        if (room == 0.0f) return mic;
        const float knee = 0.1f * room;
        const float peak = 1.0f - (knee * knee) / (size - 0.8f * room);
        return positive ? peak : -peak;
    }

    static float Blend(float current, float target) noexcept {
        if (current == target) return current;
        const float delta = target - current;
        if (delta > -0.00001f && delta < 0.00001f) return target;
        return current + delta * (1.0f / 64.0f);
    }

    // Track power, overlap and cross-correlation over ~5 ms. Nonoverlapping
    // channels get a full sum, even if a sound jumps from left to right. In
    // ordinary stereo use the half sum. For strong phase inversion add a
    // signed half difference so that the channels do not cancel. Hold the
    // polarity across zero crossings and blend changes to avoid clicks.
    float Fold(float l, float r) noexcept {
        constexpr float track = 1.0f / 256.0f;
        leftEnergy_  += track * (l * l - leftEnergy_);
        rightEnergy_ += track * (r * r - rightEnergy_);
        const float product = l * r;
        cross_   += track * (product - cross_);
        overlap_ += track * ((product < 0.0f ? -product : product) - overlap_);
        const float energy = leftEnergy_ + rightEnergy_;
        if (energy < 1.0e-22f) {
            ClearFold();
            return (l + r) * 0.5f;
        }
        if (cross_ < -0.25f * energy) {
            sumTarget_ = 0.5f;
            if (diffTarget_ == 0.0f) diffTarget_ = leftEnergy_ >= rightEnergy_ ? 0.5f : -0.5f;
        } else if (cross_ >= -0.15f * energy) {
            diffTarget_ = 0.0f;
            if (overlap_ < 0.125f * energy) sumTarget_ = 1.0f;
            else if (overlap_ >= 0.2f * energy) sumTarget_ = 0.5f;
        }
        if (!haveImage_) {
            sum_ = sumTarget_;
            diff_ = diffTarget_;
            haveImage_ = true;
        } else {
            sum_ = Blend(sum_, sumTarget_);
            diff_ = Blend(diff_, diffTarget_);
        }
        return (l + r) * sum_ + (l - r) * diff_;
    }

    void ClearFold() noexcept {
        leftEnergy_ = rightEnergy_ = cross_ = overlap_ = 0.0f;
        sum_ = sumTarget_ = 0.5f;
        diff_ = diffTarget_ = 0.0f;
        haveImage_ = false;
    }
    void ClearClip() noexcept {
        ClearFold();
        target_ = gain_ = step_ = 0.0f;
        remaining_ = 0;
    }
    void SetGain(float target) noexcept {
        if (target_ == target) return;
        if (target_ == 0.0f) {
            gain_ = target;
        } else {
            remaining_ = rampFrames_;  // 3 ms for live level changes.
            step_ = (target - gain_) / static_cast<float>(rampFrames_);
        }
        target_ = target;
    }
    float NextGain() noexcept {
        if (remaining_) {
            --remaining_;
            gain_ = remaining_ ? gain_ + step_ : target_;
        }
        return gain_;
    }

    unsigned channels_ = 0;
    bool supported_ = false;
    bool haveImage_ = false;
    float leftEnergy_ = 0, rightEnergy_ = 0, cross_ = 0, overlap_ = 0;
    float sum_ = 0.5f, sumTarget_ = 0.5f, diff_ = 0, diffTarget_ = 0;
    float target_ = 0, gain_ = 0, step_ = 0;
    unsigned remaining_ = 0, rampFrames_ = 144;
};

} // namespace maysa
