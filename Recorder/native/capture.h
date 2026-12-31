// One producer (Unity's render thread or ScreenCaptureKit), one consumer
// (Unity main thread). Never wait on either thread for a free buffer.
#include <stdlib.h>
#include <stdint.h>
#include <string.h>
#include <stdatomic.h>

#ifdef _WIN32
#define API __declspec(dllexport)
#include <tmmintrin.h>
#include <cpuid.h>
// Pack 16 pixels with four SSSE3 shuffles. Retain the scalar tail for
// unusual resolutions and machines without SSSE3.
__attribute__((target("ssse3")))
static int pack(unsigned char *dst, const unsigned char *src, int width, int bgra) {
    __m128i mask = bgra ? _mm_setr_epi8(2,1,0,6,5,4,10,9,8,14,13,12,-1,-1,-1,-1)
                        : _mm_setr_epi8(0,1,2,4,5,6,8,9,10,12,13,14,-1,-1,-1,-1);
    int x=0;
    for (; x+16<=width; x+=16) {
        const __m128i *in = (const __m128i *)(src+x*4);
        __m128i *out = (__m128i *)(dst+x*3);
        __m128i a = _mm_shuffle_epi8(_mm_loadu_si128(in),mask);
        __m128i b = _mm_shuffle_epi8(_mm_loadu_si128(in+1),mask);
        __m128i c = _mm_shuffle_epi8(_mm_loadu_si128(in+2),mask);
        __m128i d = _mm_shuffle_epi8(_mm_loadu_si128(in+3),mask);
        _mm_storeu_si128(out,   _mm_or_si128(a,_mm_slli_si128(b,12)));
        _mm_storeu_si128(out+1, _mm_or_si128(_mm_srli_si128(b,4),_mm_slli_si128(c,8)));
        _mm_storeu_si128(out+2, _mm_or_si128(_mm_srli_si128(c,8),_mm_slli_si128(d,4)));
    }
    return x;
}
#else
#define API __attribute__((visibility("default")))
#endif

typedef struct {
    int width, height, size;
    int ssse3;
    _Atomic int failed;
    _Atomic unsigned read, written;
    struct { unsigned char *rgb; int frame; } slots[3];
} Queue;

static int init(Queue *q, int w, int h) {
    if (w < 1 || h < 1 || w > 8192 || h > 8192) return 0;
    q->width = w;
    q->height = h;
    q->size = w*h*3;
#ifdef _WIN32
    unsigned a,b,c,d;
    q->ssse3 = __get_cpuid(1,&a,&b,&c,&d) && (c & bit_SSSE3);
#endif
    return 1;
}

static void dispose(Queue *q) {
    for (int i=0; i<3; i++) free(q->slots[i].rgb);
}

// Both backends produce top-down 32-bit pixels. The wire format is bottom-up RGB24.
static void publish(Queue *q, int frame, const unsigned char *src, size_t stride, int bgra) {
    unsigned n = q->written;
    if (n - q->read >= 3) return;
    unsigned slot = n % 3;
    if (!q->slots[slot].rgb) q->slots[slot].rgb = malloc(q->size);
    unsigned char *base = q->slots[slot].rgb;
    if (!base) { q->failed = 1; return; }
    for (int y=0; y<q->height; y++) {
        const unsigned char *p = src + y*stride;
        unsigned char *dst = base + (q->height-1-y)*q->width*3;
        int x = 0;
#ifdef _WIN32
        if (q->ssse3) x = pack(dst,p,q->width,bgra);
#endif
        for (; x<q->width; x++) {
            dst[3*x]   = p[4*x+(bgra ? 2 : 0)];
            dst[3*x+1] = p[4*x+1];
            dst[3*x+2] = p[4*x+(bgra ? 0 : 2)];
        }
    }
    q->slots[slot].frame = frame;
    q->written = n+1;
}

// Do not consume a completed frame until the caller has a reusable buffer.
API int read_rgb(Queue *q, void *dst, int bytes) {
    if (!q || q->failed || bytes != q->size) return -2;
    unsigned n = q->read;
    if (n == q->written) return -1;
    memcpy(dst, q->slots[n%3].rgb, bytes);
    int frame = q->slots[n%3].frame;
    q->read = n+1;
    return frame;
}
