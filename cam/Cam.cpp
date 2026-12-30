// The camera other programs see: a Media Foundation source that Windows 11's own camera service loads. No driver.
// It knows nothing about networks or webcams. It hands out whatever picture DeskFlip.exe last put in a piece of shared memory,
// and notes there that somebody is watching, so the real webcam is only on while this one is in use.
#include <windows.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mferror.h>
#include <mfvirtualcamera.h>
#include <ks.h>
#include <ksproxy.h>
#include <ksmedia.h>
#include <deque>
#include <new>
#include <string.h>

// {8F2C1D64-3B7E-4E0A-9C55-2D1F0A6B7E31}. The tests make more of them, to play the part of webcams.
#ifndef CAMERA
#define CAMERA 0x31
#define MEMORY L"Global\\DeskFlipCamera"
#endif
static const GUID CLSID_DeskFlipCam = { 0x8f2c1d64, 0x3b7e, 0x4e0a, { 0x9c, 0x55, 0x2d, 0x1f, 0x0a, 0x6b, 0x7e, CAMERA } };
static const UINT32 W = 1280, H = 720; static const DWORD FRAME = W * H * 3 / 2;
struct Head { LONG magic, w, h; volatile LONG seq, wanted; LONG spare[11]; };      // then two pictures, NV12; seq & 1 says which is whole
static const LONG MAGIC = 0x314D4344;
static volatile LONG objects = 0;

#define CHECK(x) { HRESULT hr_ = (x); if (FAILED(hr_)) return hr_; }
template <class T> struct Ptr { T* p; Ptr() : p(0) {} ~Ptr() { if (p) p->Release(); } T* operator->() { return p; } T** operator&() { return &p; } operator T*() { return p; } void Clear() { if (p) p->Release(); p = 0; } void Set(T* q) { if (q) q->AddRef(); if (p) p->Release(); p = q; } private: Ptr(const Ptr&); Ptr& operator=(const Ptr&); };
struct Lock { CRITICAL_SECTION& c; Lock(CRITICAL_SECTION& x) : c(x) { EnterCriticalSection(&c); } ~Lock() { LeaveCriticalSection(&c); } private: Lock& operator=(const Lock&); };

struct Picture
{
    HANDLE m; Head* h; ULONGLONG tried; Picture() : m(0), h(0), tried(0) {}
    ~Picture() { Close(); }
    void Close() { if (h) UnmapViewOfFile(h); if (m) CloseHandle(m); h = 0; m = 0; }
    void Take(BYTE* to)
    {
        if (!h && GetTickCount64() - tried > 500)
        {
            tried = GetTickCount64(); m = OpenFileMappingW(FILE_MAP_READ | FILE_MAP_WRITE, FALSE, MEMORY);
            if (m) { h = (Head*)MapViewOfFile(m, FILE_MAP_READ | FILE_MAP_WRITE, 0, 0, sizeof(Head) + 2 * FRAME); if (!h || h->magic != MAGIC || h->w != (LONG)W || h->h != (LONG)H) Close(); }
        }
        if (h) { InterlockedExchange(&h->wanted, (LONG)GetTickCount()); LONG s = h->seq; if (s > 0) { memcpy(to, (BYTE*)(h + 1) + (s & 1 ? FRAME : 0), FRAME); if (h->magic == MAGIC) return; } if (h->magic != MAGIC) Close(); }
        memset(to, 16, W * H); memset(to + W * H, 128, W * H / 2);
    }
};

class Source;
class Stream : public IMFMediaStream2, public IKsControl
{
    LONG refs; Source* src; Ptr<IMFMediaEventQueue> events; Ptr<IMFStreamDescriptor> sd; Ptr<IMFAttributes> attrs; CRITICAL_SECTION cs; std::deque<IUnknown*> asks; HANDLE wake, thread; volatile bool run, quit; MF_STREAM_STATE state; Picture pic;
    static DWORD WINAPI Go(void* p) { ((Stream*)p)->Loop(); return 0; }
    void Loop();
public:
    Stream(Source* s) : refs(1), src(s), wake(0), thread(0), run(false), quit(false), state(MF_STREAM_STATE_STOPPED) { InitializeCriticalSection(&cs); InterlockedIncrement(&objects); }
    ~Stream() { DeleteCriticalSection(&cs); if (wake) CloseHandle(wake); InterlockedDecrement(&objects); }
    HRESULT Init()
    {
        CHECK(MFCreateEventQueue(&events)); wake = CreateEventW(0, FALSE, FALSE, 0); IMFMediaType* t = 0; CHECK(MFCreateMediaType(&t));
        t->SetGUID(MF_MT_MAJOR_TYPE, MFMediaType_Video); t->SetGUID(MF_MT_SUBTYPE, MFVideoFormat_NV12); t->SetUINT32(MF_MT_INTERLACE_MODE, MFVideoInterlace_Progressive); t->SetUINT32(MF_MT_ALL_SAMPLES_INDEPENDENT, TRUE); t->SetUINT32(MF_MT_FIXED_SIZE_SAMPLES, TRUE); t->SetUINT32(MF_MT_SAMPLE_SIZE, FRAME); t->SetUINT32(MF_MT_DEFAULT_STRIDE, W); t->SetUINT32(MF_MT_YUV_MATRIX, MFVideoTransferMatrix_BT709); t->SetUINT32(MF_MT_VIDEO_NOMINAL_RANGE, MFNominalRange_16_235); t->SetUINT32(MF_MT_VIDEO_PRIMARIES, MFVideoPrimaries_BT709); t->SetUINT32(MF_MT_AVG_BITRATE, FRAME * 8 * 30);
        MFSetAttributeSize(t, MF_MT_FRAME_SIZE, W, H); MFSetAttributeRatio(t, MF_MT_FRAME_RATE, 30, 1); MFSetAttributeRatio(t, MF_MT_PIXEL_ASPECT_RATIO, 1, 1);
        HRESULT hr = MFCreateStreamDescriptor(0, 1, &t, &sd); if (SUCCEEDED(hr)) { Ptr<IMFMediaTypeHandler> h; hr = sd->GetMediaTypeHandler(&h); if (SUCCEEDED(hr)) hr = h->SetCurrentMediaType(t); } t->Release(); CHECK(hr);
        CHECK(MFCreateAttributes(&attrs, 4)); Mark(attrs); Ptr<IMFAttributes> a; if (SUCCEEDED(sd->QueryInterface(IID_PPV_ARGS(&a)))) Mark(a); return S_OK;
    }
    static void Mark(IMFAttributes* a) { a->SetGUID(MF_DEVICESTREAM_STREAM_CATEGORY, PINNAME_VIDEO_CAPTURE); a->SetUINT32(MF_DEVICESTREAM_STREAM_ID, 0); a->SetUINT32(MF_DEVICESTREAM_FRAMESERVER_SHARED, 1); a->SetUINT32(MF_DEVICESTREAM_ATTRIBUTE_FRAMESOURCE_TYPES, MFFrameSourceTypes_Color); }
    IMFStreamDescriptor* Descriptor() { return sd; } IMFAttributes* Attributes() { return attrs; }
    HRESULT Start(IMFMediaType* t) { Lock l(cs); if (!events) return MF_E_SHUTDOWN; (void)t; run = true; state = MF_STREAM_STATE_RUNNING; if (!thread) thread = CreateThread(0, 0, Go, this, 0, 0); return events->QueueEventParamVar(MEStreamStarted, GUID_NULL, S_OK, 0); }
    HRESULT Stop() { Lock l(cs); if (!events) return MF_E_SHUTDOWN; run = false; state = MF_STREAM_STATE_STOPPED; Drop(); return events->QueueEventParamVar(MEStreamStopped, GUID_NULL, S_OK, 0); }
    void Drop() { while (!asks.empty()) { if (asks.front()) asks.front()->Release(); asks.pop_front(); } }
    void Shutdown()
    {
        HANDLE t; { Lock l(cs); quit = true; run = false; Drop(); t = thread; thread = 0; } SetEvent(wake); if (t) { WaitForSingleObject(t, 3000); CloseHandle(t); }
        Lock l(cs); if (events) events->Shutdown(); events.Clear(); src = 0;
    }
    STDMETHODIMP QueryInterface(REFIID r, void** o)
    {
        if (!o) return E_POINTER; *o = 0; if (r == IID_IUnknown || r == __uuidof(IMFMediaEventGenerator) || r == __uuidof(IMFMediaStream) || r == __uuidof(IMFMediaStream2)) *o = static_cast<IMFMediaStream2*>(this); else if (r == __uuidof(IKsControl)) *o = static_cast<IKsControl*>(this); else return E_NOINTERFACE; AddRef(); return S_OK;
    }
    STDMETHODIMP_(ULONG) AddRef() { return InterlockedIncrement(&refs); } STDMETHODIMP_(ULONG) Release() { LONG n = InterlockedDecrement(&refs); if (!n) delete this; return n; }
    STDMETHODIMP BeginGetEvent(IMFAsyncCallback* c, IUnknown* s) { Lock l(cs); return events ? events->BeginGetEvent(c, s) : MF_E_SHUTDOWN; }
    STDMETHODIMP EndGetEvent(IMFAsyncResult* r, IMFMediaEvent** e) { Lock l(cs); return events ? events->EndGetEvent(r, e) : MF_E_SHUTDOWN; }
    STDMETHODIMP GetEvent(DWORD f, IMFMediaEvent** e) { Ptr<IMFMediaEventQueue> q; { Lock l(cs); if (!events) return MF_E_SHUTDOWN; q.Set(events); } return q->GetEvent(f, e); }
    STDMETHODIMP QueueEvent(MediaEventType t, REFGUID g, HRESULT h, const PROPVARIANT* v) { Lock l(cs); return events ? events->QueueEventParamVar(t, g, h, v) : MF_E_SHUTDOWN; }
    STDMETHODIMP GetMediaSource(IMFMediaSource** s);
    STDMETHODIMP GetStreamDescriptor(IMFStreamDescriptor** d) { if (!d) return E_POINTER; Lock l(cs); if (!events) return MF_E_SHUTDOWN; *d = sd; (*d)->AddRef(); return S_OK; }
    STDMETHODIMP RequestSample(IUnknown* token) { Lock l(cs); if (!events) return MF_E_SHUTDOWN; if (!run) return MF_E_INVALIDREQUEST; if (token) token->AddRef(); asks.push_back(token); SetEvent(wake); return S_OK; }
    STDMETHODIMP SetStreamState(MF_STREAM_STATE s) { if (s == MF_STREAM_STATE_RUNNING) return Start(0); if (s == MF_STREAM_STATE_STOPPED) return Stop(); if (s == MF_STREAM_STATE_PAUSED) { Lock l(cs); state = s; return S_OK; } return MF_E_INVALID_STATE_TRANSITION; }
    STDMETHODIMP GetStreamState(MF_STREAM_STATE* s) { if (!s) return E_POINTER; *s = state; return S_OK; }
    STDMETHODIMP_(NTSTATUS) KsProperty(PKSPROPERTY, ULONG, LPVOID, ULONG, ULONG*) { return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND); }
    STDMETHODIMP_(NTSTATUS) KsMethod(PKSMETHOD, ULONG, LPVOID, ULONG, ULONG*) { return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND); }
    STDMETHODIMP_(NTSTATUS) KsEvent(PKSEVENT, ULONG, LPVOID, ULONG, ULONG*) { return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND); }
};

class Source : public IMFMediaSourceEx, public IMFGetService, public IKsControl
{
    LONG refs; CRITICAL_SECTION cs; Ptr<IMFMediaEventQueue> events; Ptr<IMFPresentationDescriptor> pd; Ptr<IMFAttributes> attrs; Stream* stream; bool told;
public:
    Source() : refs(1), stream(0), told(false) { InitializeCriticalSection(&cs); InterlockedIncrement(&objects); }
    ~Source() { if (stream) { stream->Shutdown(); stream->Release(); } DeleteCriticalSection(&cs); InterlockedDecrement(&objects); }
    HRESULT Init(IMFAttributes* from)
    {
        CHECK(MFCreateAttributes(&attrs, 4)); if (from) from->CopyAllItems(attrs);
        Ptr<IMFSensorProfileCollection> all; Ptr<IMFSensorProfile> one; if (SUCCEEDED(MFCreateSensorProfileCollection(&all)) && SUCCEEDED(MFCreateSensorProfile(KSCAMERAPROFILE_Legacy, 0, 0, &one))) { one->AddProfileFilter(0, L"((RES==;FRT<=30,1;SUT==))"); all->AddProfile(one); attrs->SetUnknown(MF_DEVICEMFT_SENSORPROFILE_COLLECTION, all); }
        CHECK(MFCreateEventQueue(&events)); stream = new (std::nothrow) Stream(this); if (!stream) return E_OUTOFMEMORY; CHECK(stream->Init()); IMFStreamDescriptor* d = stream->Descriptor(); CHECK(MFCreatePresentationDescriptor(1, &d, &pd)); return pd->SelectStream(0);
    }
    STDMETHODIMP QueryInterface(REFIID r, void** o)
    {
        if (!o) return E_POINTER; *o = 0; if (r == IID_IUnknown || r == __uuidof(IMFMediaEventGenerator) || r == __uuidof(IMFMediaSource) || r == __uuidof(IMFMediaSourceEx)) *o = static_cast<IMFMediaSourceEx*>(this); else if (r == __uuidof(IMFGetService)) *o = static_cast<IMFGetService*>(this); else if (r == __uuidof(IKsControl)) *o = static_cast<IKsControl*>(this); else return E_NOINTERFACE; AddRef(); return S_OK;
    }
    STDMETHODIMP_(ULONG) AddRef() { return InterlockedIncrement(&refs); } STDMETHODIMP_(ULONG) Release() { LONG n = InterlockedDecrement(&refs); if (!n) delete this; return n; }
    STDMETHODIMP BeginGetEvent(IMFAsyncCallback* c, IUnknown* s) { Lock l(cs); return events ? events->BeginGetEvent(c, s) : MF_E_SHUTDOWN; }
    STDMETHODIMP EndGetEvent(IMFAsyncResult* r, IMFMediaEvent** e) { Lock l(cs); return events ? events->EndGetEvent(r, e) : MF_E_SHUTDOWN; }
    STDMETHODIMP GetEvent(DWORD f, IMFMediaEvent** e) { Ptr<IMFMediaEventQueue> q; { Lock l(cs); if (!events) return MF_E_SHUTDOWN; q.Set(events); } return q->GetEvent(f, e); }
    STDMETHODIMP QueueEvent(MediaEventType t, REFGUID g, HRESULT h, const PROPVARIANT* v) { Lock l(cs); return events ? events->QueueEventParamVar(t, g, h, v) : MF_E_SHUTDOWN; }
    STDMETHODIMP GetCharacteristics(DWORD* c) { if (!c) return E_POINTER; Lock l(cs); if (!events) return MF_E_SHUTDOWN; *c = MFMEDIASOURCE_IS_LIVE; return S_OK; }
    STDMETHODIMP CreatePresentationDescriptor(IMFPresentationDescriptor** p) { if (!p) return E_POINTER; Lock l(cs); return events ? pd->Clone(p) : MF_E_SHUTDOWN; }
    STDMETHODIMP Start(IMFPresentationDescriptor* p, const GUID* fmt, const PROPVARIANT* at)
    {
        if (!p || !at) return E_INVALIDARG; if (fmt && *fmt != GUID_NULL) return MF_E_UNSUPPORTED_TIME_FORMAT; Lock l(cs); if (!events) return MF_E_SHUTDOWN;
        PROPVARIANT now; PropVariantInit(&now); now.vt = VT_I8; now.hVal.QuadPart = MFGetSystemTime(); BOOL sel = FALSE; Ptr<IMFStreamDescriptor> d; CHECK(p->GetStreamDescriptorByIndex(0, &sel, &d));
        if (sel) { CHECK(events->QueueEventParamUnk(told ? MEUpdatedStream : MENewStream, GUID_NULL, S_OK, static_cast<IMFMediaStream2*>(stream))); told = true; CHECK(stream->Start(0)); }
        return events->QueueEventParamVar(MESourceStarted, GUID_NULL, S_OK, &now);
    }
    STDMETHODIMP Stop() { Lock l(cs); if (!events) return MF_E_SHUTDOWN; stream->Stop(); return events->QueueEventParamVar(MESourceStopped, GUID_NULL, S_OK, 0); }
    STDMETHODIMP Pause() { return MF_E_INVALID_STATE_TRANSITION; }
    STDMETHODIMP Shutdown() { Stream* s; { Lock l(cs); if (!events) return MF_E_SHUTDOWN; events->Shutdown(); events.Clear(); s = stream; stream = 0; } if (s) { s->Shutdown(); s->Release(); } return S_OK; }
    STDMETHODIMP GetSourceAttributes(IMFAttributes** a) { if (!a) return E_POINTER; Lock l(cs); if (!events) return MF_E_SHUTDOWN; *a = attrs; (*a)->AddRef(); return S_OK; }
    STDMETHODIMP GetStreamAttributes(DWORD id, IMFAttributes** a) { if (!a) return E_POINTER; Lock l(cs); if (!events) return MF_E_SHUTDOWN; if (id) return MF_E_INVALIDSTREAMNUMBER; *a = stream->Attributes(); (*a)->AddRef(); return S_OK; }
    STDMETHODIMP SetD3DManager(IUnknown*) { return S_OK; }
    STDMETHODIMP GetService(REFGUID, REFIID, void** o) { if (o) *o = 0; return MF_E_UNSUPPORTED_SERVICE; }
    STDMETHODIMP_(NTSTATUS) KsProperty(PKSPROPERTY, ULONG, LPVOID, ULONG, ULONG*) { return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND); }
    STDMETHODIMP_(NTSTATUS) KsMethod(PKSMETHOD, ULONG, LPVOID, ULONG, ULONG*) { return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND); }
    STDMETHODIMP_(NTSTATUS) KsEvent(PKSEVENT, ULONG, LPVOID, ULONG, ULONG*) { return HRESULT_FROM_WIN32(ERROR_SET_NOT_FOUND); }
};

STDMETHODIMP Stream::GetMediaSource(IMFMediaSource** s) { if (!s) return E_POINTER; Lock l(cs); if (!src) return MF_E_SHUTDOWN; *s = src; (*s)->AddRef(); return S_OK; }

// Thirty pictures a second, however fast they're asked for.
void Stream::Loop()
{
    LONGLONG due = MFGetSystemTime();
    while (!quit)
    {
        IUnknown* token = 0; bool have = false; { Lock l(cs); if (!asks.empty()) { token = asks.front(); asks.pop_front(); have = true; } } if (!have) { WaitForSingleObject(wake, 200); continue; }
        LONGLONG now = MFGetSystemTime(); if (due > now) { Sleep((DWORD)((due - now) / 10000)); now = MFGetSystemTime(); } due = (due + 333333 > now ? due : now) + 333333;
        IMFSample* s = 0; IMFMediaBuffer* b = 0; BYTE* p = 0;
        if (SUCCEEDED(MFCreateSample(&s)) && SUCCEEDED(MFCreateMemoryBuffer(FRAME, &b)) && SUCCEEDED(b->Lock(&p, 0, 0)))
        {
            pic.Take(p); b->Unlock(); b->SetCurrentLength(FRAME); s->AddBuffer(b); s->SetSampleTime(now); s->SetSampleDuration(333333); if (token) s->SetUnknown(MFSampleExtension_Token, token);
            Lock l(cs); if (events && run) events->QueueEventParamUnk(MEMediaSample, GUID_NULL, S_OK, s);
        }
        if (b) b->Release(); if (s) s->Release(); if (token) token->Release();
    }
}

// What the camera service asks for first: a set of attributes that turns into the source.
class Activate : public IMFActivate
{
    LONG refs; Ptr<IMFAttributes> a; Source* made;
public:
    Activate() : refs(1), made(0) { InterlockedIncrement(&objects); } ~Activate() { if (made) made->Release(); InterlockedDecrement(&objects); }
    HRESULT Init() { CHECK(MFCreateAttributes(&a, 4)); a->SetUINT32(MF_VIRTUALCAMERA_PROVIDE_ASSOCIATED_CAMERA_SOURCES, 1); return a->SetGUID(MFT_TRANSFORM_CLSID_Attribute, CLSID_DeskFlipCam); }
    STDMETHODIMP QueryInterface(REFIID r, void** o) { if (!o) return E_POINTER; *o = 0; if (r == IID_IUnknown || r == __uuidof(IMFAttributes) || r == __uuidof(IMFActivate)) { *o = static_cast<IMFActivate*>(this); AddRef(); return S_OK; } return E_NOINTERFACE; }
    STDMETHODIMP_(ULONG) AddRef() { return InterlockedIncrement(&refs); } STDMETHODIMP_(ULONG) Release() { LONG n = InterlockedDecrement(&refs); if (!n) delete this; return n; }
    STDMETHODIMP ActivateObject(REFIID r, void** o) { if (!o) return E_POINTER; *o = 0; if (!made) { Source* s = new (std::nothrow) Source(); if (!s) return E_OUTOFMEMORY; HRESULT hr = s->Init(a); if (FAILED(hr)) { s->Release(); return hr; } made = s; } return made->QueryInterface(r, o); }
    STDMETHODIMP ShutdownObject() { return S_OK; } STDMETHODIMP DetachObject() { if (made) made->Release(); made = 0; return S_OK; }
    STDMETHODIMP GetItem(REFGUID k, PROPVARIANT* v) { return a->GetItem(k, v); } STDMETHODIMP GetItemType(REFGUID k, MF_ATTRIBUTE_TYPE* t) { return a->GetItemType(k, t); } STDMETHODIMP CompareItem(REFGUID k, REFPROPVARIANT v, BOOL* r) { return a->CompareItem(k, v, r); } STDMETHODIMP Compare(IMFAttributes* t, MF_ATTRIBUTES_MATCH_TYPE m, BOOL* r) { return a->Compare(t, m, r); }
    STDMETHODIMP GetUINT32(REFGUID k, UINT32* v) { return a->GetUINT32(k, v); } STDMETHODIMP GetUINT64(REFGUID k, UINT64* v) { return a->GetUINT64(k, v); } STDMETHODIMP GetDouble(REFGUID k, double* v) { return a->GetDouble(k, v); } STDMETHODIMP GetGUID(REFGUID k, GUID* v) { return a->GetGUID(k, v); }
    STDMETHODIMP GetStringLength(REFGUID k, UINT32* n) { return a->GetStringLength(k, n); } STDMETHODIMP GetString(REFGUID k, LPWSTR v, UINT32 c, UINT32* n) { return a->GetString(k, v, c, n); } STDMETHODIMP GetAllocatedString(REFGUID k, LPWSTR* v, UINT32* n) { return a->GetAllocatedString(k, v, n); }
    STDMETHODIMP GetBlobSize(REFGUID k, UINT32* n) { return a->GetBlobSize(k, n); } STDMETHODIMP GetBlob(REFGUID k, UINT8* b, UINT32 c, UINT32* n) { return a->GetBlob(k, b, c, n); } STDMETHODIMP GetAllocatedBlob(REFGUID k, UINT8** b, UINT32* n) { return a->GetAllocatedBlob(k, b, n); } STDMETHODIMP GetUnknown(REFGUID k, REFIID r, LPVOID* o) { return a->GetUnknown(k, r, o); }
    STDMETHODIMP SetItem(REFGUID k, REFPROPVARIANT v) { return a->SetItem(k, v); } STDMETHODIMP DeleteItem(REFGUID k) { return a->DeleteItem(k); } STDMETHODIMP DeleteAllItems() { return a->DeleteAllItems(); } STDMETHODIMP SetUINT32(REFGUID k, UINT32 v) { return a->SetUINT32(k, v); } STDMETHODIMP SetUINT64(REFGUID k, UINT64 v) { return a->SetUINT64(k, v); } STDMETHODIMP SetDouble(REFGUID k, double v) { return a->SetDouble(k, v); }
    STDMETHODIMP SetGUID(REFGUID k, REFGUID v) { return a->SetGUID(k, v); } STDMETHODIMP SetString(REFGUID k, LPCWSTR v) { return a->SetString(k, v); } STDMETHODIMP SetBlob(REFGUID k, const UINT8* b, UINT32 n) { return a->SetBlob(k, b, n); } STDMETHODIMP SetUnknown(REFGUID k, IUnknown* u) { return a->SetUnknown(k, u); }
    STDMETHODIMP LockStore() { return a->LockStore(); } STDMETHODIMP UnlockStore() { return a->UnlockStore(); } STDMETHODIMP GetCount(UINT32* n) { return a->GetCount(n); } STDMETHODIMP GetItemByIndex(UINT32 i, GUID* k, PROPVARIANT* v) { return a->GetItemByIndex(i, k, v); } STDMETHODIMP CopyAllItems(IMFAttributes* t) { return a->CopyAllItems(t); }
};

class Factory : public IClassFactory
{
public:
    STDMETHODIMP QueryInterface(REFIID r, void** o) { if (!o) return E_POINTER; if (r == IID_IUnknown || r == IID_IClassFactory) { *o = this; return S_OK; } *o = 0; return E_NOINTERFACE; } STDMETHODIMP_(ULONG) AddRef() { return 2; } STDMETHODIMP_(ULONG) Release() { return 1; }
    STDMETHODIMP CreateInstance(IUnknown* outer, REFIID r, void** o) { if (!o) return E_POINTER; *o = 0; if (outer) return CLASS_E_NOAGGREGATION; Activate* a = new (std::nothrow) Activate(); if (!a) return E_OUTOFMEMORY; HRESULT hr = a->Init(); if (SUCCEEDED(hr)) hr = a->QueryInterface(r, o); a->Release(); return hr; }
    STDMETHODIMP LockServer(BOOL on) { if (on) InterlockedIncrement(&objects); else InterlockedDecrement(&objects); return S_OK; }
};
static Factory factory;
STDAPI DllGetClassObject(REFCLSID c, REFIID r, void** o) { if (c != CLSID_DeskFlipCam) { if (o) *o = 0; return CLASS_E_CLASSNOTAVAILABLE; } return factory.QueryInterface(r, o); }
STDAPI DllCanUnloadNow() { return objects ? S_FALSE : S_OK; }
BOOL WINAPI DllMain(HINSTANCE h, DWORD why, void*) { if (why == DLL_PROCESS_ATTACH) DisableThreadLibraryCalls(h); return TRUE; }
