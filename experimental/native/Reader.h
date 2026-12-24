#pragma once
#include "Protocol.h"
#include <bit>
#include <cstdint>
#include <cstddef>
#include <BaseAudioProcessingObject.h>

#pragma AVRT_CODE_BEGIN
#include "core/MixCore.h"

namespace maysa {
// Only the audio thread calls Process. No microphone data is ever published.
class Reader final {
    Shared* wire_{};
    MixCore dsp_;
    unsigned rate_{}, channels_{};
    LONG64 token_{}, position_{}, length_{}, last_{}, timeout_{};
    LONG64 epoch_{}, began_{}, frequency_{}, drift_{};
    bool rejected_{};
    // Keep the entire per-instance private state within a single 4 KiB page.
    static constexpr unsigned Chunk = 240;
    float copy_[Chunk * 2]{};

    static LONG64 Load(volatile LONG64* word) noexcept {
        return InterlockedCompareExchange64(word, 0, 0);
    }
    void Reject() noexcept {
        if (!rejected_) {
            rejected_ = true;
            InterlockedIncrement64(&wire_->errors);
            InterlockedExchange64(&wire_->expired, token_);
        }
    }
    unsigned ReadClip(unsigned frames, float& gain) noexcept {
        if (!wire_ || frames == 0) return 0;
        LARGE_INTEGER stamp{};
        if (!QueryPerformanceCounter(&stamp)) return 0;
        const LONG64 now = stamp.QuadPart;
        const bool gap = last_ && (now < last_ || now - last_ > drift_);
        last_ = now;
        InterlockedExchange64(&wire_->pulse, now);
        const LONG64 next = Load(&wire_->command);
        const bool fresh = token_ != next;
        if (fresh) {
            epoch_ = Load(&wire_->reservedEpoch);
            began_ = Load(&wire_->startedAt);
            position_ = 0;
            token_ = next;
            length_ = Load(&wire_->total);
            rejected_ = false;
            dsp_.Reset(rate_, channels_);
            InterlockedExchange64(&wire_->consumed, 0);
            InterlockedExchange64(&wire_->acknowledged, token_);
        }
        if (!token_ || rejected_ || (length_ > 0 && position_ == length_)) return 0;
        const LONG64 when = Load(&wire_->writtenAt);
        const LONG64 ready = Load(&wire_->published);
        // A reset can happen during decoding, before the sender publishes
        // a command. A new pulse alone cannot revive the old reservation.
        if (Load(&wire_->epoch) != epoch_ || Load(&wire_->expired) == token_
            || (!fresh && gap) || began_ <= 0
            || (began_ > now && began_ - now > drift_)
            || (began_ <= now && now - began_ > drift_ + (position_ / rate_) * frequency_
                + (position_ % rate_) * frequency_ / rate_)
            || when <= 0 || (when <= now && now - when > timeout_)
            || (when > now && when - now > timeout_) || length_ <= 0
            || length_ > static_cast<LONG64>(rate_) * 60 * 60 * 4
            || ready < position_ || ready > length_ || ready - position_ > Capacity) {
            Reject();
            return 0;
        }
        const LONG64 left = length_ - position_;
        const unsigned count = left < frames ? static_cast<unsigned>(left) : frames;
        if (count > Capacity || ready - position_ < count) {
            Reject(); // No catch-up or replay after starvation.
            return 0;
        }
        gain = std::bit_cast<float>(InterlockedCompareExchange(&wire_->gainBits, 0, 0));
        return count;
    }
public:
    void Configure(Shared* wire, unsigned rate, unsigned channels, LONG64 frequency, unsigned block = 0) noexcept {
        wire_ = wire;
        channels_ = channels;
        rate_ = rate;
        timeout_ = frequency * TimeoutMs / 1000;
        frequency_ = frequency;
        const auto blockMs = wire && rate ? static_cast<LONG64>(block) * 1000 / rate : 0;
        const LONG64 limitMs = blockMs <= 25 ? 65 : (blockMs >= 80 ? 180 : blockMs * 2 + 20);
        drift_ = frequency * limitMs / 1000;
        token_ = position_ = length_ = last_ = 0;
        rejected_ = false;
        dsp_.Reset(rate_, channels_);
    }
    void Cancel() noexcept {
        if (!wire_) return;
        // Do not depend on the prior generation's rejection latch. A reset
        // before a new command's first callback must also invalidate that command.
        InterlockedExchange64(&wire_->pulse, 0);
        InterlockedIncrement64(&wire_->epoch);
        const auto token = Load(&wire_->command);
        if (token) InterlockedExchange64(&wire_->expired, token);
    }
    bool Process(const float* mic, bool silent, float* out, unsigned frames) noexcept {
        float gain{};
        const auto count = ReadClip(frames, gain);
        unsigned mixed = 0;
        while (mixed < count) {
            const unsigned start = static_cast<unsigned>((position_ + mixed) % Capacity);
            unsigned n = count - mixed;
            if (n > Chunk) n = Chunk;
            if (n > Capacity - start) n = Capacity - start;
            for (unsigned j = 0; j < 2 * n; ++j) copy_[j] = wire_->stereo[2 * start + j];
            // A concurrent Stop or Play discards this chunk before the DSP reads it.
            if (Load(&wire_->command) != token_ || Load(&wire_->epoch) != epoch_) break;
            const unsigned offset = mixed * channels_;
            dsp_.Process(silent ? nullptr : mic + offset, silent, copy_, n, gain, out + offset, n);
            mixed += n;
        }
        if (mixed < frames) {
            const unsigned offset = mixed * channels_;
            dsp_.Process(silent ? nullptr : mic + offset, silent, nullptr, 0, 0, out + offset, frames - mixed);
        }
        if (mixed) {
            position_ += mixed;
            InterlockedExchange64(&wire_->consumed, position_);
        }
        if (!silent) return true;
        for (unsigned i = 0; i < mixed * channels_; ++i) {
            if (out[i] != 0.0f) return true;
        }
        return false;
    }
};
} // namespace maysa
#pragma AVRT_CODE_END
