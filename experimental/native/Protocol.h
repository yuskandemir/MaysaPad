#pragma once
#include <windows.h>
#include <cstddef>
#include <cstdint>

namespace maysa {
static constexpr GUID ClassId = {0x673266D4,0x15B4,0x4172,{0x9E,0xF8,0x05,0x71,0xC1,0x9B,0x26,0xAF}};
static constexpr GUID EffectId = {0xF0313302,0x6FA8,0x42CF,{0x87,0x0D,0x44,0x67,0xE3,0xC2,0x2E,0x62}};
constexpr unsigned Slots = 4;
constexpr unsigned Capacity = 4080; // Eight 4 KiB pages including header, 85 ms at 48 kHz.
constexpr unsigned Magic = 0x3541594D;
constexpr unsigned Version = 2;
constexpr unsigned TimeoutMs = 180;

// All wire fields are untrusted, including those originally written by the APO.
// Never take buffer lengths, offsets, addresses or local counters from the client.
// Aligned 64-bit words have a single publisher. Each generation has one reader.
struct alignas(64) Shared final {
    unsigned magic, version, rate, channels;
    volatile LONG64 pulse, acknowledged, consumed, errors, online, expired;
    volatile LONG64 command, writtenAt, total, published;
    volatile LONG gainBits;
    unsigned maxBlock;
    volatile LONG64 epoch, reservedEpoch, startedAt;
    float stereo[Capacity * 2];
};
static_assert(sizeof(void*) == 8);
static_assert(offsetof(Shared, pulse) == 16 && offsetof(Shared, expired) == 56);
static_assert(offsetof(Shared, command) == 64 && offsetof(Shared, gainBits) == 96);
static_assert(offsetof(Shared, epoch) == 104 && offsetof(Shared, startedAt) == 120);
static_assert(offsetof(Shared, stereo) == 128 && sizeof(Shared) == 32768);
} // namespace maysa
