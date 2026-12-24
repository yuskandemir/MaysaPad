#include <windows.h>
#include <new>
#include <initguid.h>
#include <mmdeviceapi.h>
#include <BaseAudioProcessingObject.h>
#include <AudioEngineExtensionAPO.h>
#include "Transport.h"
#include "Reader.h"

namespace maysa {
static const AVRT_DATA APO_REG_PROPERTIES properties = {ClassId,
    static_cast<APO_FLAG>(APO_FLAG_DEFAULT | APO_FLAG_INPLACE), L"MaysaPad Microphone",
    L"MaysaPad", 1, 0, 1, 1, 1, 1, ULONG_MAX, 1, {__uuidof(IAudioProcessingObject)}};
static volatile LONG objects = 0;

#pragma AVRT_VTABLES_BEGIN
class Microphone final : public CBaseAudioProcessingObject, public IAudioSystemEffects3 {
    volatile LONG refs_{1};
    bool enabled_{}, discovery_{};
    unsigned maxFrames_{};
    Reader reader_;
    Transport transport_;

    static GUID IdFrom(IPropertyStore* store) noexcept {
        GUID id{};
        PROPVARIANT value{};
        if (store && SUCCEEDED(store->GetValue(PKEY_AudioEndpoint_GUID, &value))
            && value.vt == VT_LPWSTR && value.pwszVal) {
            if (FAILED(IIDFromString(value.pwszVal, &id))) id = GUID_NULL;
        }
        PropVariantClear(&value);
        return id;
    }
    // The last item is the endpoint. A combined USB audio device can also
    // expose a render pin. Never create a writer channel for that pin.
    static GUID CaptureId(IMMDeviceCollection* devices, GUID expected) noexcept {
        UINT count{};
        IMMDevice* endpoint{};
        if (FAILED(devices->GetCount(&count)) || !count
            || FAILED(devices->Item(count - 1, &endpoint)) || !endpoint) return GUID_NULL;
        IMMEndpoint* descriptor{};
        EDataFlow flow = eAll;
        GUID id{};
        if (SUCCEEDED(endpoint->QueryInterface(IID_PPV_ARGS(&descriptor))) && descriptor) {
            if (SUCCEEDED(descriptor->GetDataFlow(&flow)) && flow == eCapture) {
                IPropertyStore* store{};
                if (SUCCEEDED(endpoint->OpenPropertyStore(STGM_READ, &store)) && store) {
                    id = IdFrom(store);
                    store->Release();
                }
            }
            descriptor->Release();
        }
        endpoint->Release();
        return (expected == GUID_NULL || expected == id) ? id : GUID_NULL;
    }
    template<class T> void ReadOptions(const T& init) noexcept {
        discovery_ = init.InitializeForDiscoveryOnly != FALSE;
        enabled_ = init.AudioProcessingMode == AUDIO_SIGNALPROCESSINGMODE_DEFAULT
            || init.AudioProcessingMode == AUDIO_SIGNALPROCESSINGMODE_COMMUNICATIONS;
        if (!enabled_) return;
        auto id = IdFrom(init.pAPOEndpointProperties);
        if (init.pDeviceCollection) {
            id = CaptureId(init.pDeviceCollection, id);
            if (id == GUID_NULL) { enabled_ = false; return; }
        }
        if (!discovery_ && id != GUID_NULL) transport_.Prepare(id, init.pDeviceCollection != nullptr);
    }
public:
    Microphone() : CBaseAudioProcessingObject(&properties) { InterlockedIncrement(&objects); }
    ~Microphone() override { transport_.Close(); InterlockedDecrement(&objects); }
    static void* operator new(size_t size, const std::nothrow_t&) noexcept {
        // The standalone COM host has no Audio Engine realtime heap.
        // Pin this object's private callback state for its complete lifetime.
        void* data = VirtualAlloc(nullptr, size, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE);
        if (!data || VirtualLock(data, size)) return data;
        VirtualFree(data, 0, MEM_RELEASE);
        return nullptr;
    }
    static void operator delete(void* data) noexcept {
        if (data) {
            VirtualUnlock(data, sizeof(Microphone));
            VirtualFree(data, 0, MEM_RELEASE);
        }
    }
    static void operator delete(void* data, const std::nothrow_t&) noexcept { operator delete(data); }

    STDMETHODIMP QueryInterface(REFIID id, void** out) override {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (id == __uuidof(IUnknown) || id == __uuidof(IAudioProcessingObject))
            *out = static_cast<IAudioProcessingObject*>(this);
        else if (id == __uuidof(IAudioProcessingObjectRT))
            *out = static_cast<IAudioProcessingObjectRT*>(this);
        else if (id == __uuidof(IAudioProcessingObjectConfiguration))
            *out = static_cast<IAudioProcessingObjectConfiguration*>(this);
        else if (id == __uuidof(IAudioSystemEffects3) || id == __uuidof(IAudioSystemEffects2)
              || id == __uuidof(IAudioSystemEffects))
            *out = static_cast<IAudioSystemEffects3*>(this);
        else return E_NOINTERFACE;
        AddRef();
        return S_OK;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&refs_); }
    STDMETHODIMP_(ULONG) Release() override {
        const auto n = InterlockedDecrement(&refs_);
        if (!n) delete this;
        return n;
    }
    STDMETHODIMP Initialize(UINT32 size, BYTE* data) override {
        if (m_bIsInitialized) return APOERR_ALREADY_INITIALIZED;
        if (!data || (size != sizeof(APOInitSystemEffects3) && size != sizeof(APOInitSystemEffects2)))
            return E_INVALIDARG;
        const auto& base = *reinterpret_cast<const APOInitBaseStruct*>(data);
        if (base.cbSize != size) return E_INVALIDARG;
        if (base.clsid != ClassId) return APOERR_INVALID_APO_CLSID;
        if (size == sizeof(APOInitSystemEffects3))
            ReadOptions(*reinterpret_cast<const APOInitSystemEffects3*>(data));
        else ReadOptions(*reinterpret_cast<const APOInitSystemEffects2*>(data));
        m_bIsInitialized = true;
        return S_OK;
    }
    STDMETHODIMP LockForProcess(UINT32 ni, APO_CONNECTION_DESCRIPTOR** in, UINT32 no,
                                APO_CONNECTION_DESCRIPTOR** out) override {
        if (!m_bIsInitialized) return APOERR_NOT_INITIALIZED;
        if (m_bIsLocked) return APOERR_APO_LOCKED;
        if (ni != 1 || no != 1) return APOERR_NUM_CONNECTIONS_INVALID;
        if (!in || !out || !in[0] || !out[0] || !in[0]->pFormat || !out[0]->pFormat)
            return E_INVALIDARG;
        if (in[0]->u32MaxFrameCount > out[0]->u32MaxFrameCount)
            return APOERR_INVALID_OUTPUT_MAXFRAMECOUNT;
        auto hr = CBaseAudioProcessingObject::LockForProcess(ni, in, no, out);
        if (FAILED(hr)) return hr;
        maxFrames_ = in[0]->u32MaxFrameCount;
        const auto rate = static_cast<unsigned>(GetFramesPerSecond());
        const auto channels = GetSamplesPerFrame();
        LARGE_INTEGER frequency{};
        Shared* wire{};
        if (enabled_ && !discovery_ && (rate == 48000 || rate == 44100)
            && (channels == 1 || channels == 2) && maxFrames_ <= Capacity
            && QueryPerformanceFrequency(&frequency))
            wire = transport_.Open(rate, channels, maxFrames_);
        reader_.Configure(wire, rate, channels, frequency.QuadPart, maxFrames_);
        return hr;
    }
    STDMETHODIMP UnlockForProcess() override {
        const auto hr = CBaseAudioProcessingObject::UnlockForProcess();
        if (SUCCEEDED(hr)) {
            maxFrames_ = 0;
            reader_.Configure(nullptr, 0, 0, 0);
            transport_.Close();
        }
        return hr;
    }
    STDMETHODIMP Reset() override {
        reader_.Cancel();
        return CBaseAudioProcessingObject::Reset();
    }
    STDMETHODIMP GetEffectsList(GUID** array, UINT* count, HANDLE) override {
        if (!array || !count) return E_POINTER;
        *count = 0;
        *array = nullptr;
        if (!enabled_) return S_OK;
        *array = static_cast<GUID*>(CoTaskMemAlloc(sizeof(GUID)));
        if (!*array) return E_OUTOFMEMORY;
        **array = EffectId;
        *count = 1;
        return S_OK;
    }
    STDMETHODIMP GetControllableSystemEffectsList(AUDIO_SYSTEMEFFECT** array, UINT* count, HANDLE) override {
        if (!array || !count) return E_POINTER;
        *count = 0;
        *array = nullptr;
        if (!enabled_) return S_OK;
        *array = static_cast<AUDIO_SYSTEMEFFECT*>(CoTaskMemAlloc(sizeof(AUDIO_SYSTEMEFFECT)));
        if (!*array) return E_OUTOFMEMORY;
        **array = {EffectId, FALSE, AUDIO_SYSTEMEFFECT_STATE_ON};
        *count = 1;
        return S_OK;
    }
    STDMETHODIMP SetAudioSystemEffectState(GUID id, AUDIO_SYSTEMEFFECT_STATE) override {
        return id == EffectId ? E_ACCESSDENIED : E_INVALIDARG;
    }
    STDMETHODIMP_(void) APOProcess(UINT32, APO_CONNECTION_PROPERTY**, UINT32, APO_CONNECTION_PROPERTY**) override;
};
#pragma AVRT_VTABLES_END
static_assert(sizeof(Microphone) <= 4096, "Only one locked private page per stream");

#pragma AVRT_CODE_BEGIN
STDMETHODIMP_(void) Microphone::APOProcess(UINT32 ni, APO_CONNECTION_PROPERTY** in, UINT32 no,
        APO_CONNECTION_PROPERTY** out) {
    if (no != 1 || !out || !out[0]) return;
    auto& result = *out[0];
    if (!m_bIsLocked || ni != 1 || !in || !in[0] || !result.pBuffer
        || in[0]->u32ValidFrameCount > maxFrames_ || in[0]->u32ValidFrameCount == 0
        || (in[0]->u32BufferFlags != BUFFER_VALID && in[0]->u32BufferFlags != BUFFER_SILENT)
        || (in[0]->u32BufferFlags == BUFFER_VALID && !in[0]->pBuffer)) {
        result.u32BufferFlags = BUFFER_INVALID;
        result.u32ValidFrameCount = 0;
        return;
    }
    const auto& source = *in[0];
    const bool valid = reader_.Process(reinterpret_cast<const float*>(source.pBuffer),
        source.u32BufferFlags == BUFFER_SILENT, reinterpret_cast<float*>(result.pBuffer),
        source.u32ValidFrameCount);
    result.u32ValidFrameCount = source.u32ValidFrameCount;
    result.u32BufferFlags = valid ? BUFFER_VALID : BUFFER_SILENT;
}
#pragma AVRT_CODE_END

class Factory final : public IClassFactory {
    volatile LONG refs_{1};
public:
    Factory() { InterlockedIncrement(&objects); }
    ~Factory() { InterlockedDecrement(&objects); }
    STDMETHODIMP QueryInterface(REFIID id, void** out) override {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (id != __uuidof(IUnknown) && id != __uuidof(IClassFactory)) return E_NOINTERFACE;
        *out = static_cast<IClassFactory*>(this);
        AddRef();
        return S_OK;
    }
    STDMETHODIMP_(ULONG) AddRef() override { return InterlockedIncrement(&refs_); }
    STDMETHODIMP_(ULONG) Release() override {
        const auto n = InterlockedDecrement(&refs_);
        if (!n) delete this;
        return n;
    }
    STDMETHODIMP CreateInstance(IUnknown* outer, REFIID id, void** out) override {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (outer) return CLASS_E_NOAGGREGATION;
        auto* apo = new(std::nothrow) Microphone;
        if (!apo) return E_OUTOFMEMORY;
        const auto hr = apo->QueryInterface(id, out);
        apo->Release();
        return hr;
    }
    STDMETHODIMP LockServer(BOOL lock) override {
        if (lock) InterlockedIncrement(&objects);
        else InterlockedDecrement(&objects);
        return S_OK;
    }
};
} // namespace maysa

STDAPI DllGetClassObject(REFCLSID cls, REFIID id, void** out) {
    if (!out) return E_POINTER;
    *out = nullptr;
    if (cls != maysa::ClassId) return CLASS_E_CLASSNOTAVAILABLE;
    auto* factory = new(std::nothrow) maysa::Factory;
    if (!factory) return E_OUTOFMEMORY;
    const auto hr = factory->QueryInterface(id, out);
    factory->Release();
    return hr;
}

STDAPI DllCanUnloadNow() {
    return InterlockedCompareExchange(&maysa::objects, 0, 0) == 0 ? S_OK : S_FALSE;
}
