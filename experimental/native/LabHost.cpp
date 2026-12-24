// Offline host. It uses no audio endpoints, registry entries, or microphone data.
// A separate copy of this process can represent each synthetic recording app.
#include <windows.h>
#include <initguid.h>
#include <mmdeviceapi.h>
#include <BaseAudioProcessingObject.h>
#include <AudioEngineExtensionAPO.h>
#include <propsys.h>
#include <propvarutil.h>
#include <wrl/client.h>
#include <wrl/implements.h>
#include <algorithm>
#include <cmath>
#include <cstdint>
#include <iostream>
#include <array>
#include <string>
#include <vector>
#include <stdexcept>
#include <iomanip>
#include <bit>
#include <mutex>
#include <memory>
#include <thread>
#include <atomic>
#include "Protocol.h"

namespace {
using Microsoft::WRL::ComPtr;
using namespace maysa;
using GetClassFn = HRESULT(STDAPICALLTYPE*)(REFCLSID, REFIID, LPVOID*);
using UnloadFn = HRESULT(STDAPICALLTYPE*)();
ComPtr<IClassFactory> factory;
void Check(bool valid, const char* label) {
    if (!valid) throw std::runtime_error(label);
}
void Result(HRESULT hr, const char* label) {
    if (FAILED(hr)) {
        std::cerr << label << " HRESULT 0x" << std::hex << static_cast<unsigned>(hr) << std::dec << std::endl;
        throw std::runtime_error(label);
    }
}
#define OK(call) Result((call), #call)
LONG64 Clock() {
    LARGE_INTEGER t{};
    QueryPerformanceCounter(&t);
    return t.QuadPart;
}
// No real device is enumerated. The capture and render fixtures deliberately
// share the same GUID so that changing the data-flow test will fail the suite.
class Device final : public Microsoft::WRL::RuntimeClass<
        Microsoft::WRL::RuntimeClassFlags<Microsoft::WRL::ClassicCom>, IMMDeviceCollection, IMMDevice, IMMEndpoint> {
    ComPtr<IPropertyStore> store_;
    EDataFlow flow_;
public:
    explicit Device(IPropertyStore* store, EDataFlow flow) : store_(store), flow_(flow) {}
    STDMETHODIMP GetCount(UINT* count) override { *count = 1; return S_OK; }
    STDMETHODIMP Item(UINT index, IMMDevice** result) override {
        if (index) return E_INVALIDARG;
        *result = static_cast<IMMDevice*>(this);
        AddRef();
        return S_OK;
    }
    STDMETHODIMP GetDataFlow(EDataFlow* flow) override { *flow = flow_; return S_OK; }
    STDMETHODIMP OpenPropertyStore(DWORD access,IPropertyStore** result) override {
        if (access != STGM_READ) return E_ACCESSDENIED;
        return store_.CopyTo(result);
    }
    STDMETHODIMP GetId(LPWSTR*) override { return E_NOTIMPL; }
    STDMETHODIMP GetState(DWORD* state) override { *state = DEVICE_STATE_ACTIVE; return S_OK; }
    STDMETHODIMP Activate(REFIID, DWORD, PROPVARIANT*, void**) override { return E_NOTIMPL; }
};

struct Stream {
    ComPtr<IAudioProcessingObject> apo;
    ComPtr<IAudioProcessingObjectRT> rt;
    ComPtr<IAudioProcessingObjectConfiguration> config;
    ComPtr<IAudioSystemEffects3> effects;
    ComPtr<IAudioMediaType> format;
    std::vector<float> mic, output;
    unsigned rate, channels, frames;
    bool inPlace, locked{};
    Stream(REFGUID endpoint, unsigned hz, unsigned ch, REFGUID mode, bool same = false,
           bool discovery = false, bool v2 = false, EDataFlow flow = eCapture, unsigned periodMs = 10)
           : rate(hz), channels(ch), frames(hz * periodMs / 1000), inPlace(same) {
        OK(factory->CreateInstance(nullptr, IID_PPV_ARGS(&apo)));
        OK(apo.As(&rt));
        OK(apo.As(&config));
        OK(apo.As(&effects));
        Check(apo->Initialize(0, nullptr) == E_INVALIDARG, "initializer bounds");
        Check(config->LockForProcess(0, nullptr, 0, nullptr) == APOERR_NOT_INITIALIZED, "lock before init");
        ComPtr<IUnknown> identity, fromRt, fromFx;
        OK(apo.As(&identity));
        OK(rt.As(&fromRt));
        OK(effects.As(&fromFx));
        Check(identity.Get() == fromRt.Get() && identity.Get() == fromFx.Get(), "COM identity");
        APOInitSystemEffects3 empty{};
        empty.APOInit.cbSize = sizeof(empty);
        Check(apo->Initialize(sizeof(empty), reinterpret_cast<BYTE*>(&empty)) == APOERR_INVALID_APO_CLSID,
            "unknown init CLSID");
        APO_REG_PROPERTIES* reg{};
        OK(apo->GetRegistrationProperties(&reg));
        Check(reg && reg->clsid == ClassId && reg->Flags == 15 && reg->u32MaxInstances == ULONG_MAX
           && reg->u32NumAPOInterfaces == 1 && reg->iidAPOInterfaceList[0] == __uuidof(IAudioProcessingObject),
           "registration mismatch");
        CoTaskMemFree(reg);
        ComPtr<IPropertyStore> store;
        OK(PSCreateMemoryPropertyStore(IID_PPV_ARGS(&store)));
        wchar_t text[40]{};
        Check(StringFromGUID2(endpoint, text, ARRAYSIZE(text)) > 0, "GUID");
        PROPVARIANT value{};
        OK(InitPropVariantFromString(text, &value));
        OK(store->SetValue(PKEY_AudioEndpoint_GUID, value));
        PropVariantClear(&value);
        auto device = Microsoft::WRL::Make<Device>(store.Get(), flow);
        Check(device != nullptr, "device");
        auto init = [&](auto& options) {
            options.pDeviceCollection = device.Get();
            options.APOInit = {sizeof(options), ClassId};
            options.pAPOEndpointProperties = store.Get();
            options.AudioProcessingMode = mode;
            options.InitializeForDiscoveryOnly = discovery;
            OK(apo->Initialize(sizeof(options), reinterpret_cast<BYTE*>(&options)));
            Check(apo->Initialize(sizeof(options), reinterpret_cast<BYTE*>(&options)) == APOERR_ALREADY_INITIALIZED,
                  "duplicate initialize");
        };
        if (v2) { APOInitSystemEffects2 s{}; init(s); }
        else { APOInitSystemEffects3 s{}; init(s); }
        const UINT expected = mode == AUDIO_SIGNALPROCESSINGMODE_RAW || flow != eCapture ? 0 : 1;
        UINT count{};
        GUID* list{};
        OK(effects->GetEffectsList(&list, &count, nullptr));
        Check(count == expected && (!count || list[0] == EffectId), "effects list");
        CoTaskMemFree(list);
        AUDIO_SYSTEMEFFECT* effectsList{};
        OK(effects->GetControllableSystemEffectsList(&effectsList, &count, nullptr));
        Check(count == expected && (!count || (effectsList[0].id == EffectId && !effectsList[0].canSetState
            && effectsList[0].state == AUDIO_SYSTEMEFFECT_STATE_ON)), "effects v3");
        CoTaskMemFree(effectsList);
        HNSTIME latency = -1;
        OK(apo->GetLatency(&latency));
        Check(latency == 0, "unexpected latency");
        UNCOMPRESSEDAUDIOFORMAT spec{KSDATAFORMAT_SUBTYPE_IEEE_FLOAT, channels, 4, 32,
            static_cast<float>(rate), static_cast<DWORD>(channels == 1 ? KSAUDIO_SPEAKER_MONO :
                channels == 6 ? KSAUDIO_SPEAKER_5POINT1 : KSAUDIO_SPEAKER_STEREO)};
        OK(CreateAudioMediaTypeFromUncompressedAudioFormat(&spec, &format));
        ComPtr<IAudioMediaType> supportedIn, supportedOut;
        Check(apo->IsInputFormatSupported(nullptr, format.Get(), &supportedIn) == S_OK && supportedIn,
              "float input negotiation");
        Check(apo->IsOutputFormatSupported(format.Get(), format.Get(), &supportedOut) == S_OK && supportedOut,
              "float output negotiation");
        spec.guidFormatType = KSDATAFORMAT_SUBTYPE_PCM;
        spec.dwBytesPerSampleContainer = 2;
        spec.dwValidBitsPerSample = 16;
        ComPtr<IAudioMediaType> integer, alternative;
        OK(CreateAudioMediaTypeFromUncompressedAudioFormat(&spec, &integer));
        Check(apo->IsInputFormatSupported(nullptr, integer.Get(), &alternative) != S_OK,
            "integer format must be negotiated before mixing");
        mic.resize(frames * channels);
        output.resize(mic.size());
        Lock();
    }
    void Lock() {
        APO_CONNECTION_DESCRIPTOR input{APO_CONNECTION_BUFFER_TYPE_EXTERNAL, reinterpret_cast<UINT_PTR>(mic.data()),
            frames, format.Get(), APO_CONNECTION_DESCRIPTOR_SIGNATURE};
        auto result = input;
        if (!inPlace) result.pBuffer = reinterpret_cast<UINT_PTR>(output.data());
        auto *i = &input, *o = &result;
        result.u32MaxFrameCount = frames - 1;
        Check(config->LockForProcess(1, &i, 1, &o) == APOERR_INVALID_OUTPUT_MAXFRAMECOUNT, "output bounds");
        result.u32MaxFrameCount = frames;
        OK(config->LockForProcess(1, &i, 1, &o));
        locked = true;
        Check(config->LockForProcess(1, &i, 1, &o) == APOERR_APO_LOCKED, "double lock");
        Check(rt->CalcInputFrames(frames) == frames && rt->CalcOutputFrames(frames) == frames, "frames");
    }
    void Unlock() {
        OK(config->UnlockForProcess());
        locked = false;
    }
    ~Stream() { if (locked) config->UnlockForProcess(); }
    const float* Samples() const { return (inPlace ? mic : output).data(); }
    APO_CONNECTION_PROPERTY Tick(APO_BUFFER_FLAGS state = BUFFER_VALID, unsigned n = 0) {
        APO_CONNECTION_PROPERTY input{reinterpret_cast<UINT_PTR>(mic.data()), n ? n : frames, state,
            APO_CONNECTION_PROPERTY_SIGNATURE};
        APO_CONNECTION_PROPERTY result{reinterpret_cast<UINT_PTR>(Samples()), 0, BUFFER_INVALID,
            APO_CONNECTION_PROPERTY_SIGNATURE};
        auto *i = &input, *o = &result;
        rt->APOProcess(1, &i, 1, &o);
        return result;
    }
};

struct Channel {
    HANDLE handle{};
    Shared* wire{};
    Channel(REFGUID endpoint, unsigned index = 0) {
        DWORD session{};
        ProcessIdToSessionId(GetCurrentProcessId(), &session);
        wchar_t name[140]{}, text[40]{};
        StringFromGUID2(endpoint, text, ARRAYSIZE(text));
        StringCchPrintfW(name, ARRAYSIZE(name), L"Local\\MaysaPad.Lab.V2.%lu.%s.%u", session, text, index);
        handle = OpenFileMappingW(FILE_MAP_WRITE, FALSE, name);
        if (handle) wire = static_cast<Shared*>(MapViewOfFile(handle, FILE_MAP_WRITE, 0, 0, sizeof(Shared)));
    }
    ~Channel() {
        if (wire) UnmapViewOfFile(wire);
        if (handle) CloseHandle(handle);
    }
};

void Test() {
    GUID endpoint{};
    OK(CoCreateGuid(&endpoint));
    for (auto hz : {48000u, 44100u, 32000u}) for (auto channels : {1u, 2u})
    for (auto mode : {AUDIO_SIGNALPROCESSINGMODE_DEFAULT, AUDIO_SIGNALPROCESSINGMODE_COMMUNICATIONS,
                      AUDIO_SIGNALPROCESSINGMODE_RAW}) for (bool same : {false, true}) {
        Stream s(endpoint, hz, channels, mode, same, false, same);
        Channel channel(endpoint);
        auto* page = channel.wire;
        const bool supported = hz != 32000 && mode != AUDIO_SIGNALPROCESSINGMODE_RAW;
        if (supported != (page != nullptr))
            std::cerr << hz << "Hz, " << channels << " channels, " << same << " in-place. Expected page="
                << supported << ", last error " << GetLastError() << std::endl;
        Check(supported == (page != nullptr), "wrong transport binding");
        for (size_t i = 0; i < s.mic.size(); ++i) s.mic[i] = static_cast<float>(i) / 2000.0f;
        const auto original = s.mic;
        auto block = s.Tick();
        Check(block.u32BufferFlags == BUFFER_VALID && block.u32ValidFrameCount == s.frames
            && std::equal(original.begin(), original.end(), s.Samples()), "identity");
        Check(s.Tick(BUFFER_INVALID).u32BufferFlags == BUFFER_INVALID, "invalid input");
        Check(s.Tick(BUFFER_VALID, s.frames + 1).u32BufferFlags == BUFFER_INVALID, "frame bounds");
        Check(s.Tick(BUFFER_SILENT).u32BufferFlags == BUFFER_SILENT, "empty input");
        if (!supported) continue;
        Check(page->pulse && page->online && page->rate == hz && page->channels == channels
              && page->magic == Magic && page->version == Version, "header");
        Check(std::all_of(std::begin(page->stereo),std::end(page->stereo),[](float x){return x==0;}),
            "no microphone data in ring");
        auto play = [&](LONG64 token, LONG64 length, LONG64 ready, LONG64 when) {
            InterlockedExchange64(&page->command, 0);
            std::fill(std::begin(page->stereo), std::end(page->stereo), .25f);
            page->total = length;
            page->published = ready;
            page->gainBits = std::bit_cast<LONG>(1.f);
            page->reservedEpoch = page->epoch;
            page->startedAt = Clock();
            page->writtenAt = when;
            InterlockedExchange64(&page->command, token);
        };
        play(1, s.frames + 17, s.frames + 17, Clock());
        Check(s.Tick(BUFFER_SILENT).u32BufferFlags == BUFFER_VALID &&
              s.Samples()[0] == .25f && page->consumed == s.frames, "clip in silent mic");
        s.mic = original;
        s.Tick();
        Check(s.Samples()[0] == .25f && s.Samples()[channels * 17] == original[channels * 17]
            && page->consumed == s.frames + 17, "partial block");
        s.mic = original;
        s.Tick();
        Check(std::equal(original.begin(),original.end(),s.Samples()), "completed clip repeated");
        play(2, 800, 800, 1);
        s.Tick();
        Check(page->expired == 2 && page->consumed == 0, "expired sender");
        page->writtenAt = Clock();
        s.Tick();
        Check(page->consumed == 0, "stale clip revived");
        play(3, 800, 1, Clock());
        s.Tick();
        Check(page->expired == 3, "starvation");
        play(4, LLONG_MAX, 900, Clock());
        s.Tick();
        Check(page->expired == 4, "malformed length");
        play(5, 900, LLONG_MIN, Clock());
        s.Tick();
        Check(page->expired == 5, "malformed publication");
        play(6, 900, 900, Clock());
        page->gainBits = std::bit_cast<LONG>(NAN);
        s.mic = original;
        s.Tick();
        Check(std::equal(original.begin(),original.end(),s.Samples()), "bad gain");
        play(7, 900, 900, Clock());
        s.Tick();
        OK(s.apo->Reset());
        Check(page->expired == 7 && !page->pulse && page->epoch == 1, "reset generation");
        play(8, 900, 900, Clock());
        OK(s.apo->Reset());
        Check(page->expired == 8 && page->epoch == 2, "reset before acknowledgement");
        Check(s.Tick(BUFFER_SILENT).u32BufferFlags == BUFFER_SILENT, "reset must not replay");
        play(9, 900, 900, Clock());
        page->reservedEpoch = 1;
        Check(s.Tick(BUFFER_SILENT).u32BufferFlags == BUFFER_SILENT && page->expired == 9,
            "pending reservation survived reset");
        play(10, 900, 900, Clock());
        page->startedAt = 1;
        Check(s.Tick(BUFFER_SILENT).u32BufferFlags == BUFFER_SILENT && page->expired == 10,
            "delayed start ignored");
        play(11, 900, 900, Clock());
        Check(s.Tick(BUFFER_SILENT).u32BufferFlags == BUFFER_VALID && page->consumed == s.frames,
            "explicit new play after reset");
        s.Unlock();
        Check(page->online == 0 && page->pulse == 0, "detach");
        s.Lock();
        Channel next(endpoint, 1);
        Check(next.wire && next.wire->command == 0, "stale slot reused");
    }
    {
        Stream surround(endpoint, 48000, 6, AUDIO_SIGNALPROCESSINGMODE_DEFAULT);
        for (unsigned i=0; i<surround.mic.size(); ++i)
            surround.mic[i] = static_cast<float>(i%20) * .01f;
        surround.Tick();
        Channel unused(endpoint);
        Check(!unused.wire && surround.mic == surround.output, "multichannel bypass");
        std::cout << "PASS 5.1 bypass, compatible floats, integer renegotiation, COM identity and init guards" << std::endl;
    }
    for (auto flow : {eRender, eAll}) {
        Stream speaker(endpoint, 48000, 1, AUDIO_SIGNALPROCESSINGMODE_DEFAULT, false, false, false, flow);
        Channel hidden(endpoint);
        Check(!hidden.wire, "render or unknown direction must never receive clips");
    }
    {
        std::vector<std::unique_ptr<Stream>> sessions;
        for (unsigned i = 0; i < Slots + 1; ++i) {
            sessions.push_back(std::make_unique<Stream>(endpoint, 48000, 1, AUDIO_SIGNALPROCESSINGMODE_DEFAULT));
            auto& stream = *sessions.back();
            stream.mic[0] = .125f;
            const auto block = stream.Tick();
            Check(block.u32BufferFlags == BUFFER_VALID && stream.Samples()[0] == .125f, "parallel identity");
            Channel slot(endpoint, i);
            if ((i < Slots) != (slot.wire != nullptr)) std::cerr << "unbound stream " << i << std::endl;
            Check((i < Slots) == (slot.wire != nullptr), "slot limit");
        }
        for (unsigned i = 0; i < Slots; ++i) {
            Channel slot(endpoint, i);
            auto* p = slot.wire;
            Check(p && p->pulse && p->online, "offline sibling stream");
            std::fill(std::begin(p->stereo), std::end(p->stereo), .01f * (i + 1));
            p->total = 480;
            p->published = 480;
            p->gainBits = std::bit_cast<LONG>(1.0f);
            p->startedAt = Clock();
            p->writtenAt = Clock();
            InterlockedExchange64(&p->command, 1 + i);
        }
        for (unsigned i = 0; i <= Slots; ++i) {
            auto& stream = *sessions[i];
            stream.Tick(BUFFER_SILENT);
            Check(stream.Samples()[0] == (i == Slots ? 0.f : .01f * (i + 1)), "independent slots");
        }
        std::cout << "PASS four readers in one host, overflow bypass" << std::endl;
    }
    Stream discovery(endpoint, 48000, 1, AUDIO_SIGNALPROCESSINGMODE_DEFAULT, false, true);
    Channel absent(endpoint);
    Check(!absent.wire, "discovery should not arm");
    std::cout << "PASS 36 format/mode/buffer cases, COM, render exclusion, discovery, in-place, bypass, bounds, reset and stale data" << std::endl;
}


// A deterministic integration fixture supplied over pipes by the .NET tests.
// All inputs are existing demo clips from an isolated library. Never open a
// recording device or save the user's audio. Exercise short buffers and wrap.
void Fixture() {
    auto read = [](void* target, DWORD size) {
        auto* at = static_cast<BYTE*>(target);
        while (size) {
            DWORD n = 0;
            Check(ReadFile(GetStdHandle(STD_INPUT_HANDLE), at, size, &n, nullptr) && n > 0, "fixture input");
            at += n; size -= n;
        }
    };
    DWORD spec[3]{};
    read(spec, sizeof(spec));
    const unsigned count = spec[0], length = spec[1], offset = spec[2];
    Check(count > 0 && count <= 48000 * 5 && length > 0 && length <= count && offset <= count - length,
        "fixture lengths");
    std::vector<float> source(count), clip(length), result(2 * count);
    read(source.data(), count * static_cast<DWORD>(sizeof(float)));
    read(clip.data(), length * static_cast<DWORD>(sizeof(float)));
    GUID id{};
    OK(CoCreateGuid(&id));
    Stream s(id, 48000, 1, AUDIO_SIGNALPROCESSINGMODE_DEFAULT);
    Channel slot(id);
    auto* page = slot.wire;
    Check(page != nullptr, "fixture binding");
    constexpr std::array<unsigned, 13> sizes{480,1,17,64,120,127,128,160,239,240,241,441,479};
    for (unsigned pass = 0; pass < 2; ++pass) {
        unsigned block = 0, sent = 0;
        for (unsigned pos = 0; pos < count;) {
            unsigned n = (std::min)(count - pos, sizes[block++ % sizes.size()]);
            if (pos < offset) n = (std::min)(n, offset - pos);
            if (pass && pos >= offset) {
                const unsigned consumed = (std::min)(pos - offset, length);
                if (pos == offset) {
                    page->gainBits = std::bit_cast<LONG>(1.f);
                    page->total = length;
                } else Check(page->consumed == consumed, "fixture cursor");
                const unsigned top = (std::min)(length, consumed + Capacity);
                while (sent < top) {
                    const auto index = 2 * (sent % Capacity);
                    page->stereo[index] = page->stereo[index + 1] = clip[sent];
                    ++sent;
                }
                InterlockedExchange64(&page->published, sent);
                InterlockedExchange64(&page->writtenAt, Clock());
                if (pos == offset) {
                    InterlockedExchange64(&page->startedAt, Clock());
                    InterlockedExchange64(&page->command, 731);
                }
            }
            std::copy_n(source.data() + pos, n, s.mic.data());
            auto out = s.Tick(BUFFER_VALID, n);
            Check(out.u32BufferFlags == BUFFER_VALID && out.u32ValidFrameCount == n, "fixture process");
            std::copy_n(s.Samples(), n, result.data() + pass * count + pos);
            pos += n;
        }
    }
    Check(page->consumed == length && !page->errors, "fixture transport");
    DWORD bytes = static_cast<DWORD>(result.size() * sizeof(float));
    auto* at = reinterpret_cast<BYTE*>(result.data());
    while (bytes) {
        DWORD n = 0;
        Check(WriteFile(GetStdHandle(STD_OUTPUT_HANDLE), at, bytes, &n, nullptr) && n > 0, "fixture output");
        at += n; bytes -= n;
    }
}

// 300 Hz artificial microphone + expected 1000 Hz test clip. Statistics cover
// the synthetic buffers only. Communication with the parent is over stdio.
struct Counters {
    LONG64 blocks{}, changed{}, starts{}, first{}, last{}, ends{}, errors{}, modified{}, endedAt{};
    bool mixing{};
    double micSum{}, clipSin{}, clipCos{}, peak{};
    void Add(Stream& s, const APO_CONNECTION_PROPERTY& block, LONG64 time, bool silent) {
        ++blocks;
        if (block.u32ValidFrameCount != s.frames || block.u32BufferFlags == BUFFER_INVALID) ++errors;
        bool different = false;
        double mic = 0, sine = 0, cosine = 0;
        const double step = 6.283185307179586 / s.rate;
        for (unsigned i = 0; i < s.frames; ++i) {
            const float value = s.Samples()[i * s.channels];
            const float original = silent ? 0 : s.mic[i * s.channels];
            if (!std::isfinite(value) || std::abs(value) > 1.f) ++errors;
            const double delta = value - original;
            if (std::abs(delta) > 0.000001) {
                different = true;
                ++modified;
                peak = (std::max)(peak, std::abs(delta));
            }
            mic += value * std::sin(step * 300 * i);
            sine += delta * std::sin(step * 1000 * i);
            cosine += delta * std::cos(step * 1000 * i);
        }
        if (different) {
            if (!mixing) { ++starts; first = time; }
            last = time;
            ++changed;
            micSum += 2 * mic / s.frames;
            clipSin += 2 * sine / s.frames;
            clipCos += 2 * cosine / s.frames;
            if (block.u32BufferFlags != BUFFER_VALID) ++errors;
        } else if (mixing) { ++ends; endedAt = time; }
        mixing = different;
    }
    void Report() const {
        const double count = changed ? static_cast<double>(changed) : 1.0;
        std::cout << "STAT " << blocks << " " << changed << " " << starts << " " << first << " " << last
                  << " " << ends << " " << errors << " " << modified << " " << endedAt << " " << (mixing ? 1 : 0)
                  << " " << std::setprecision(10) << micSum / count << " " << std::hypot(clipSin, clipCos) / count
                  << " " << peak << std::endl;
    }
};

void Listen(int argc, wchar_t** argv) {
    GUID endpoint{};
    Check((argc == 6 || argc == 7) && IIDFromString(argv[2], &endpoint) == S_OK && endpoint != GUID_NULL, "usage");
    const unsigned hz = std::stoul(argv[3]), channels = std::stoul(argv[4]);
    Check((hz == 48000 || hz == 44100) && (channels == 1 || channels == 2), "lab format");
    const auto mode = std::wstring(argv[5]);
    const auto periodMs = argc == 7 ? std::stoul(argv[6]) : 10u;
    Check(periodMs == 10 || periodMs == 20 || (periodMs == 5 && hz == 48000), "capture period");
    Check(mode == L"default" || mode == L"comm" || mode == L"raw", "mode");
    Stream stream(endpoint, hz, channels,
        mode == L"raw" ? AUDIO_SIGNALPROCESSINGMODE_RAW :
        mode == L"comm" ? AUDIO_SIGNALPROCESSINGMODE_COMMUNICATIONS : AUDIO_SIGNALPROCESSINGMODE_DEFAULT,
        false, false, false, eCapture, periodMs);
    for (size_t i = 0; i < stream.mic.size(); ++i)
        stream.mic[i] = static_cast<float>(.1 * std::sin(6.283185307179586 * 300 * (i / channels) / hz));
    Counters counters;
    std::mutex gate;
    bool paused = false, silent = false;
    std::atomic<bool> done{};
    const auto timer = CreateWaitableTimerExW(nullptr, nullptr,
        CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, TIMER_ALL_ACCESS);
    Check(timer != nullptr, "timer");
    LARGE_INTEGER frequency{};
    QueryPerformanceFrequency(&frequency);
    const auto step = frequency.QuadPart * periodMs / 1000;
    std::jthread worker([&] {
        auto due = Clock();
        bool ready = false;
        while (!done) {
            {
                std::lock_guard<std::mutex> guard(gate);
                if (!paused) {
                    const auto block = stream.Tick(silent ? BUFFER_SILENT : BUFFER_VALID);
                    counters.Add(stream, block, Clock(), silent);
                    if (!ready) { std::cout << "READY" << std::endl; ready = true; }
                }
            }
            due += step;
            auto delta = due - Clock();
            // Model a fixed-rate capture device. Short timer stalls can queue
            // successive blocks, but must not permanently lose samples. Keep
            // long pauses visible to the reader and cap work after sleep.
            if (delta <= -frequency.QuadPart * 180 / 1000) { due = Clock(); delta = 0; }
            if (delta > 0) {
                LARGE_INTEGER wait{};
                wait.QuadPart = -(delta * 10000000 / frequency.QuadPart + 1);
                if (SetWaitableTimer(timer, &wait, 0, nullptr, nullptr, FALSE))
                    WaitForSingleObject(timer, 30);
                else Sleep(10);
            }
        }
    });
    std::string command;
    while (std::getline(std::cin, command) && command != "quit") {
        std::lock_guard<std::mutex> guard(gate);
        if (command == "stats") { counters.Report(); continue; }
        if (command == "clear") counters = {};
        else if (command == "pause") paused = true;
        else if (command == "resume") paused = false;
        else if (command == "silent") silent = true;
        else if (command == "voice") silent = false;
        else if (command == "reset") stream.apo->Reset();
        else { std::cout << "ERR" << std::endl; continue; }
        std::cout << "OK" << std::endl;
    }
    done = true;
    worker.join();
    CloseHandle(timer);
}

} // namespace

int wmain(int argc, wchar_t** argv) {
    try {
        OK(CoInitializeEx(nullptr, COINIT_MULTITHREADED));
        wchar_t self[32768]{};
        auto size = GetModuleFileNameW(nullptr, self, ARRAYSIZE(self));
        Check(size && size < ARRAYSIZE(self), "host path");
        std::wstring path(self);
        path.resize(path.find_last_of(L'\\') + 1);
        path += L"MaysaPadApo.dll";
        const auto dll = LoadLibraryExW(path.c_str(), nullptr,
            LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR | LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!dll) std::cerr << "load error " << GetLastError() << std::endl;
        Check(dll != nullptr, "APO DLL");
        const auto getClass = std::bit_cast<GetClassFn>(GetProcAddress(dll, "DllGetClassObject"));
        const auto unload = std::bit_cast<UnloadFn>(GetProcAddress(dll, "DllCanUnloadNow"));
        Check(getClass && unload && unload() == S_OK, "COM exports");
        Check(getClass(GUID_NULL, IID_PPV_ARGS(&factory)) == CLASS_E_CLASSNOTAVAILABLE, "unknown CLSID");
        OK(getClass(ClassId, IID_PPV_ARGS(&factory)));
        Check(unload() == S_FALSE, "factory lifetime");
        ComPtr<IUnknown> outer;
        Check(factory->CreateInstance(factory.Get(), IID_PPV_ARGS(&outer)) == CLASS_E_NOAGGREGATION,
            "aggregation");
        if (argc == 1 || (argc == 2 && std::wstring(argv[1]) == L"--check")) Test();
        else if (argc == 2 && std::wstring(argv[1]) == L"--fixture") Fixture();
        else if (std::wstring(argv[1]) == L"--listen") Listen(argc, argv);
        else throw std::runtime_error("unsupported command");
        factory.Reset();
        Check(unload() == S_OK, "leaked references");
        FreeLibrary(dll);
        CoUninitialize();
        return 0;
    } catch (const std::exception& ex) {
        std::cerr << "FAIL " << ex.what() << std::endl;
        return 1;
    }
}