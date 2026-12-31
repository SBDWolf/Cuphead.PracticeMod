// Standalone Windows smoke test and microbenchmark. No game or saved data.
#include "d3d.c"
#include <stdio.h>
#include <assert.h>

static long long ticks(void) {
    LARGE_INTEGER t;
    QueryPerformanceCounter(&t);
    return t.QuadPart;
}

int main(void) {
    const int width = 1920, height = 1080, count = 240;
    ID3D11Device *d = NULL;
    ID3D11DeviceContext *ctx = NULL;
    LARGE_INTEGER frequency;
    QueryPerformanceFrequency(&frequency);
    double ms = 1000.0/frequency.QuadPart;
    HRESULT hr = D3D11CreateDevice(NULL,D3D_DRIVER_TYPE_HARDWARE,NULL,D3D11_CREATE_DEVICE_SINGLETHREADED,NULL,0,
                                   D3D11_SDK_VERSION,&d,NULL,&ctx);
    if (FAILED(hr)) { printf("No D3D11 device: %lx\n",hr); return 1; }
    for (int bgra=0; bgra<2; bgra++) {
        D3D11_TEXTURE2D_DESC t = {0};
        t.Width = width; t.Height = height;
        t.MipLevels = t.ArraySize = t.SampleDesc.Count = 1;
        t.Format = bgra ? DXGI_FORMAT_B8G8R8A8_UNORM : DXGI_FORMAT_R8G8B8A8_UNORM;
        t.BindFlags = D3D11_BIND_RENDER_TARGET;
        ID3D11Texture2D *tex = NULL;
        ID3D11RenderTargetView *view = NULL;
        unsigned char *pixels = malloc(width*height*4);
        for (int i=0; i<width*height; i++) {
            pixels[4*i] = i < width*height/2 ? 255 : 0;
            pixels[4*i+1] = 77;
            pixels[4*i+2] = 255-pixels[4*i];
            pixels[4*i+3] = 255;
        }
        D3D11_SUBRESOURCE_DATA data = {pixels,width*4,0};
        assert(SUCCEEDED(ID3D11Device_CreateTexture2D(d,&t,&data,&tex)));
        assert(SUCCEEDED(ID3D11Device_CreateRenderTargetView(d,(ID3D11Resource*)tex,NULL,&view)));
        ID3D11DeviceContext_OMSetRenderTargets(ctx,1,&view,NULL);
        for (int mode=0; mode<3; mode++) {
            int w = mode == 2 ? 1280 : width, h = mode == 2 ? 720 : height;
            Capture *c = open_capture((ID3D11Resource*)tex,width,height,w,h,60);
            assert(c);
            ID3D11Resource_GetDevice(c->deviceSource,&c->dev);
            ID3D11Device_GetImmediateContext(c->dev,&c->ctx);
            long long elapsed = 0, worst = 0;
            int got = 0, prev = -1;
            for (int i=-10; i<count; i++) {
                long long start = ticks();
                if (mode == 0) {
                    if (!c->staging[0]) assert(configure(c,t.Format));
                    ID3D11Resource *src = (ID3D11Resource*)c->staging[0];
                    ID3D11DeviceContext_CopyResource(ctx,src,(ID3D11Resource*)tex);
                    D3D11_MAPPED_SUBRESOURCE map;
                    assert(SUCCEEDED(ID3D11DeviceContext_Map(ctx,src,0,D3D11_MAP_READ,0,&map)));
                    publish(&c->q,i+10,map.pData,map.RowPitch,bgra);
                    ID3D11DeviceContext_Unmap(ctx,src,0);
                } else render(enqueue(c,i+10));
                int frame = read_rgb(&c->q,pixels,w*h*3);
                long long dt = ticks()-start;
                assert(frame != -2);
                if (i>=0) { elapsed += dt; if (dt>worst) worst=dt; }
                if (frame>=0) {
                    assert(frame>prev);
                    prev=frame;
                    if (i>=0) got++;
                    assert(pixels[0]==255*bgra && pixels[1]==77 && pixels[w*h*3-3]==255*(1-bgra));
                }
                ID3D11DeviceContext_Flush(ctx);
                Sleep(4);
            }
            printf("%s %s %dx%d: %.3f ms mean %.3f worst, %d/%d frames\n",
                   bgra?"BGRA":"RGBA",mode?"async":"sync",w,h,elapsed*ms/count,worst*ms,got,count);
            assert(got>0);
            render(enqueue(c,-1));
        }
        free(pixels);
        DROP(view); DROP(tex);
    }
    DROP(ctx); DROP(d);
    return 0;
}
