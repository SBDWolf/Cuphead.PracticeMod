#define COBJMACROS
#define WIN32_LEAN_AND_MEAN
#define INITGUID
#include <d3d11_1.h>
#include <d3dcompiler.h>
#include "capture.h"

#define DROP(p) do { if (p) (p)->lpVtbl->Release(p); } while (0)
#define CHECK(call) do { if (FAILED(call)) return 0; } while (0)

typedef struct {
    Queue q;
    int stopEvent;
    int width, height, bgra;
    ID3D11Device *dev;
    ID3D11DeviceContext *ctx;
    ID3D11Texture2D *staging[3], *input, *output;
    ID3D11ShaderResourceView *srv;
    ID3D11RenderTargetView *rtv;
    ID3D11DeviceContext1 *ctx1;
    ID3DDeviceContextState *scale;
    ID3D11Resource *deviceSource;
    DXGI_FORMAT format;
    unsigned head, tail;
    int frames[3];
} Capture;

static void destroy(Capture *c) {
    for (int i=0; i<3; i++) DROP(c->staging[i]);
    DROP(c->scale); DROP(c->ctx1); DROP(c->srv); DROP(c->rtv);
    DROP(c->input); DROP(c->output); DROP(c->ctx); DROP(c->dev);
    dispose(&c->q);
    free(c);
}

// Unity can create a single-threaded device, which forbids deferred contexts.
// Bind a private pipeline state on the render thread and restore the entire
// Unity pipeline before returning, including any previously bound targets.
static int scaler(Capture *c, ID3D11DeviceContext *dc, ID3DBlob *vs, ID3DBlob *ps) {
    ID3D11VertexShader *vertex = NULL;
    ID3D11PixelShader *pixel = NULL;
    ID3D11SamplerState *sampler = NULL;
    ID3D11Device *d = c->dev;
    D3D11_SAMPLER_DESC desc = {0};
    desc.Filter = D3D11_FILTER_MIN_MAG_LINEAR_MIP_POINT;
    desc.AddressU = desc.AddressV = desc.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
    desc.ComparisonFunc = D3D11_COMPARISON_NEVER;
    desc.MaxAnisotropy = 1;
    D3D11_VIEWPORT vp = {0,0,(float)c->q.width,(float)c->q.height,0,1};
    int ok = 0;
    if (FAILED(ID3D11Device_CreateVertexShader(d, ID3D10Blob_GetBufferPointer(vs), ID3D10Blob_GetBufferSize(vs), NULL, &vertex)) ||
        FAILED(ID3D11Device_CreatePixelShader(d, ID3D10Blob_GetBufferPointer(ps), ID3D10Blob_GetBufferSize(ps), NULL, &pixel)) ||
        FAILED(ID3D11Device_CreateSamplerState(d, &desc, &sampler))) goto done;
    ID3DDeviceContextState *prior = NULL;
    ID3D11DeviceContext1_SwapDeviceContextState(c->ctx1,c->scale,&prior);
    ID3D11DeviceContext_OMSetRenderTargets(dc,1,&c->rtv,NULL);
    ID3D11DeviceContext_RSSetViewports(dc,1,&vp);
    ID3D11DeviceContext_IASetPrimitiveTopology(dc,D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);
    ID3D11DeviceContext_VSSetShader(dc,vertex,NULL,0);
    ID3D11DeviceContext_PSSetShader(dc,pixel,NULL,0);
    ID3D11DeviceContext_PSSetSamplers(dc,0,1,&sampler);
    ID3D11DeviceContext_PSSetShaderResources(dc,0,1,&c->srv);
    ID3D11DeviceContext1_SwapDeviceContextState(c->ctx1,prior,NULL);
    DROP(prior);
    ok = 1;
done:
    DROP(vertex); DROP(pixel); DROP(sampler);
    return ok;
}

static int make_scaler(Capture *c) {
    static const char shader[] =
        "struct V {float4 p:SV_Position;float2 uv:TEXCOORD0;};"
        "V vs(uint i:SV_VertexID){V v;v.uv=float2((i<<1)&2,i&2);"
        "v.p=float4(v.uv*float2(2,-2)+float2(-1,1),0,1);return v;}"
        "Texture2D tex;SamplerState s;float4 ps(V v):SV_Target{return tex.Sample(s,v.uv);}";
    ID3D11Device1 *dev1 = NULL;
    CHECK(ID3D11DeviceContext_QueryInterface(c->ctx,&IID_ID3D11DeviceContext1,(void**)&c->ctx1));
    CHECK(ID3D11Device_QueryInterface(c->dev,&IID_ID3D11Device1,(void**)&dev1));
    D3D_FEATURE_LEVEL level = ID3D11Device_GetFeatureLevel(c->dev);
    UINT flags = (ID3D11Device_GetCreationFlags(c->dev) & D3D11_CREATE_DEVICE_SINGLETHREADED)
        ? D3D11_1_CREATE_DEVICE_CONTEXT_STATE_SINGLETHREADED : 0;
    HRESULT hr = ID3D11Device1_CreateDeviceContextState(dev1,flags,&level,1,D3D11_SDK_VERSION,
                                                        &IID_ID3D11Device,NULL,&c->scale);
    DROP(dev1);
    CHECK(hr);
    ID3DBlob *vs = NULL, *ps = NULL;
    int ok = 0;
    HMODULE lib = LoadLibraryExW(L"d3dcompiler_47.dll",NULL,LOAD_LIBRARY_SEARCH_SYSTEM32);
    if (!lib) return 0;
    pD3DCompile compile = (pD3DCompile)GetProcAddress(lib,"D3DCompile");
    if (compile &&
        SUCCEEDED(compile(shader,sizeof(shader)-1,NULL,NULL,NULL,"vs","vs_4_0",0,0,&vs,NULL)) &&
        SUCCEEDED(compile(shader,sizeof(shader)-1,NULL,NULL,NULL,"ps","ps_4_0",0,0,&ps,NULL)))
        ok = scaler(c,c->ctx,vs,ps);
    DROP(vs); DROP(ps);
    FreeLibrary(lib);
    return ok;
}

static int configure(Capture *c, DXGI_FORMAT format) {
    c->format = format;
    switch (format) {
        case DXGI_FORMAT_B8G8R8A8_UNORM: case DXGI_FORMAT_B8G8R8A8_UNORM_SRGB:
        case DXGI_FORMAT_B8G8R8A8_TYPELESS: c->bgra = 1; break;
        case DXGI_FORMAT_R8G8B8A8_UNORM: case DXGI_FORMAT_R8G8B8A8_UNORM_SRGB:
        case DXGI_FORMAT_R8G8B8A8_TYPELESS: break;
        default: return 0;
    }
    D3D11_TEXTURE2D_DESC t = {0};
    t.MipLevels = t.ArraySize = t.SampleDesc.Count = 1;
    t.Format = c->bgra ? DXGI_FORMAT_B8G8R8A8_UNORM : DXGI_FORMAT_R8G8B8A8_UNORM;
    t.Width = c->q.width;
    t.Height = c->q.height;
    if (c->width != c->q.width || c->height != c->q.height) {
        t.BindFlags = D3D11_BIND_RENDER_TARGET;
        CHECK(ID3D11Device_CreateTexture2D(c->dev,&t,NULL,&c->output));
        CHECK(ID3D11Device_CreateRenderTargetView(c->dev,(ID3D11Resource*)c->output,NULL,&c->rtv));
        t.BindFlags = D3D11_BIND_SHADER_RESOURCE;
        t.Width = c->width;
        t.Height = c->height;
        CHECK(ID3D11Device_CreateTexture2D(c->dev,&t,NULL,&c->input));
        CHECK(ID3D11Device_CreateShaderResourceView(c->dev,(ID3D11Resource*)c->input,NULL,&c->srv));
        if (!make_scaler(c)) return 0;
    }
    t.Width = c->q.width;
    t.Height = c->q.height;
    t.BindFlags = 0;
    t.Usage = D3D11_USAGE_STAGING;
    t.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
    for (int i=0; i<3; i++) CHECK(ID3D11Device_CreateTexture2D(c->dev,&t,NULL,&c->staging[i]));
    return 1;
}

static int capture(Capture *c, int frame, ID3D11Texture2D *source) {
    D3D11_TEXTURE2D_DESC t;
    ID3D11Texture2D_GetDesc(source,&t);
    if (t.Width != c->width || t.Height != c->height || t.ArraySize != 1 ||
        t.MipLevels != 1 || t.SampleDesc.Count != 1) return 0;
    if (!c->staging[0] && !configure(c,t.Format)) return 0;
    if (c->format != t.Format) return 0;
    ID3D11DeviceContext *ctx = c->ctx;
    if (c->head != c->tail) {
        unsigned i = c->head % 3;
        ID3D11Resource *src = (ID3D11Resource*)c->staging[i];
        D3D11_MAPPED_SUBRESOURCE mapped;
        HRESULT hr = ID3D11DeviceContext_Map(ctx,src,0,D3D11_MAP_READ,D3D11_MAP_FLAG_DO_NOT_WAIT,&mapped);
        if (SUCCEEDED(hr)) {
            publish(&c->q,c->frames[i],mapped.pData,mapped.RowPitch,c->bgra);
            ID3D11DeviceContext_Unmap(ctx,src,0);
            c->head++;
        } else if (hr != DXGI_ERROR_WAS_STILL_DRAWING) return 0;
    }
    if (c->tail - c->head == 3) return 1;
    if (c->scale) {
        ID3D11DeviceContext_CopyResource(ctx,(ID3D11Resource*)c->input,(ID3D11Resource*)source);
        ID3DDeviceContextState *prior = NULL;
        ID3D11DeviceContext1_SwapDeviceContextState(c->ctx1,c->scale,&prior);
        ID3D11DeviceContext_Draw(ctx,3,0);
        ID3D11DeviceContext1_SwapDeviceContextState(c->ctx1,prior,NULL);
        DROP(prior);
        source = c->output;
    }
    unsigned i = c->tail++ % 3;
    c->frames[i] = frame;
    ID3D11DeviceContext_CopyResource(ctx,(ID3D11Resource*)c->staging[i],(ID3D11Resource*)source);
    return 1;
}

// GL.IssuePluginEvent takes an int, not a pointer. Queue the session and index
// together so a late callback cannot write to a new attempt after a retry.
typedef struct { _Atomic int busy; Capture *session; int frame; } Event;
static Event events[32];

static void __stdcall render(int id) {
    if ((unsigned)id >= 32 || !events[id].busy) return;
    Event *e = &events[id];
    Capture *c = e->session;
    if (e->frame < 0) destroy(c);
    else if (!c->q.failed) {
        if (!c->ctx) {
            ID3D11Resource_GetDevice(c->deviceSource,&c->dev);
            ID3D11Device_GetImmediateContext(c->dev,&c->ctx);
        }
        ID3D11RenderTargetView *view = NULL;
        ID3D11Resource *res = NULL;
        ID3D11DeviceContext_OMGetRenderTargets(c->ctx,1,&view,NULL);
        if (view) ID3D11RenderTargetView_GetResource(view,&res);
        D3D11_RESOURCE_DIMENSION dim = D3D11_RESOURCE_DIMENSION_UNKNOWN;
        if (res) ID3D11Resource_GetType(res,&dim);
        if (dim != D3D11_RESOURCE_DIMENSION_TEXTURE2D || !capture(c,e->frame,(ID3D11Texture2D*)res)) c->q.failed = 1;
        DROP(res); DROP(view);
    }
    e->busy = 0;
}

API void *callback(void) { return render; }
static int reserve(Capture *c, int frame) {
    for (int i=0; i<32; i++) {
        if (events[i].busy) continue;
        events[i].session = c;
        events[i].frame = frame;
        events[i].busy = 1;
        return i;
    }
    return -1;
}
API int enqueue(Capture *c, int frame) {
    return frame < 0 ? c->stopEvent : reserve(c,frame);
}

API Capture *open_capture(ID3D11Resource *texture, int width, int height, int w, int h, int fps) {
    if (!texture) return NULL;
    Capture *c = calloc(1,sizeof(Capture));
    if (!c || !init(&c->q,w,h)) { free(c); return NULL; }
    // Reserve cleanup up front even if the render queue later fills.
    c->stopEvent = reserve(c,-1);
    if (c->stopEvent < 0) { free(c); return NULL; }
    c->width = width;
    c->height = height;
    c->deviceSource = texture;
    return c;
}
