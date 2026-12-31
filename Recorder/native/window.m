// ScreenCaptureKit, window only. Late binding keeps older macOS builds
// loadable without an Apple SDK or any additional user-installed libraries.
#include "capture.h"
#include <dlfcn.h>
#include <unistd.h>
#include <dispatch/dispatch.h>

typedef struct { int64_t value; int32_t scale; uint32_t flags; int64_t epoch; } MediaTime;
#include <objc/runtime.h>
extern void *CMSampleBufferGetImageBuffer(void *);
extern int CVPixelBufferLockBaseAddress(void *, unsigned long);
extern int CVPixelBufferUnlockBaseAddress(void *, unsigned long);
extern void *CVPixelBufferGetBaseAddress(void *);
extern size_t CVPixelBufferGetBytesPerRow(void *);
extern size_t CVPixelBufferGetWidth(void *);
extern size_t CVPixelBufferGetHeight(void *);
extern uint32_t CVPixelBufferGetPixelFormatType(void *);

// Only the public selectors used below. Class references to optional
// frameworks use objc_getClass after dlopen, never a hard dependency.
@interface NSObject (CaptureSelectors)
+ (id)sharedApplication;
- (id)mainWindow;
- (long)windowNumber;
- (id)windows;
- (unsigned long)count;
- (id)objectAtIndex:(unsigned long)i;
- (unsigned)windowID;
- (id)owningApplication;
- (int)processID;
+ (void)getShareableContentWithCompletionHandler:(void (^)(id,id))block;
- (id)initWithDesktopIndependentWindow:(id)window;
- (void)setWidth:(size_t)w;
- (void)setHeight:(size_t)h;
- (void)setShowsCursor:(_Bool)show;
- (void)setPixelFormat:(uint32_t)format;
- (void)setMinimumFrameInterval:(MediaTime)time;
- (id)initWithFilter:(id)filter configuration:(id)cfg delegate:(id)delegate;
- (_Bool)addStreamOutput:(id)output type:(long)type sampleHandlerQueue:(dispatch_queue_t)queue error:(id *)error;
- (void)startCaptureWithCompletionHandler:(void (^)(id))completion;
- (void)stopCaptureWithCompletionHandler:(void (^)(id))completion;
@end

@interface CupheadWindowFrames : NSObject {
@public
    Queue q;
    _Atomic int stopped;
    _Atomic int index;
    id stream;
    dispatch_queue_t work;
}
@end

@implementation CupheadWindowFrames
- (void)dealloc { dispose(&q); }
- (void)stream:(id)sender didStopWithError:(id)error { q.failed = 1; }
- (void)stream:(id)sender didOutputSampleBuffer:(void *)buffer ofType:(long)type {
    if (type || stopped) return;
    void *p = CMSampleBufferGetImageBuffer(buffer);
    if (!p) return;
    if (CVPixelBufferGetWidth(p) != q.width || CVPixelBufferGetHeight(p) != q.height ||
        CVPixelBufferGetPixelFormatType(p) != 0x42475241) { q.failed = 1; return; }
    if (CVPixelBufferLockBaseAddress(p,1)) return;
    const unsigned char *src = CVPixelBufferGetBaseAddress(p);
    if (src) publish(&q,index,src,CVPixelBufferGetBytesPerRow(p),1);
    CVPixelBufferUnlockBaseAddress(p,1);
}
@end

API void *open_capture(void *unused, int width, int height, int w, int h, int fps) {
    _Bool (*allowed)(void) = dlsym(RTLD_DEFAULT,"CGPreflightScreenCaptureAccess");
    if (!allowed || !allowed()) return NULL;
    static void *kit;
    if (!kit) kit = dlopen("/System/Library/Frameworks/ScreenCaptureKit.framework/ScreenCaptureKit",RTLD_LAZY|RTLD_GLOBAL);
    if (!kit) return NULL;
    Protocol *output = objc_getProtocol("SCStreamOutput");
    Protocol *delegate = objc_getProtocol("SCStreamDelegate");
    if (!output || !delegate) return NULL;
    class_addProtocol([CupheadWindowFrames class],output);
    class_addProtocol([CupheadWindowFrames class],delegate);
    long number = [[[objc_getClass("NSApplication") sharedApplication] mainWindow] windowNumber];
    if (number <= 0) return NULL;
    CupheadWindowFrames *s = [[CupheadWindowFrames alloc] init];
    if (!s || !init(&s->q,w,h)) return NULL;
    s->work = dispatch_queue_create("cuphead.recording",DISPATCH_QUEUE_SERIAL);
    [objc_getClass("SCShareableContent") getShareableContentWithCompletionHandler:^(id content,id error) {
        dispatch_async(s->work, ^{
            if (s->stopped) return;
            id windows = [content windows], window = nil;
            for (unsigned long i=0; i<[windows count]; i++) {
                id candidate = [windows objectAtIndex:i];
                if ([candidate windowID] == number && [[candidate owningApplication] processID] == getpid()) {
                    window = candidate;
                    break;
                }
            }
            if (!window) { s->q.failed = 1; return; }
            id filter = [[objc_getClass("SCContentFilter") alloc] initWithDesktopIndependentWindow:window];
            id cfg = [[objc_getClass("SCStreamConfiguration") alloc] init];
            [cfg setWidth:w];
            [cfg setHeight:h];
            [cfg setShowsCursor:0];
            [cfg setPixelFormat:0x42475241];
            [cfg setMinimumFrameInterval:(MediaTime){1,fps,1,0}];
            s->stream = [[objc_getClass("SCStream") alloc] initWithFilter:filter configuration:cfg delegate:s];
            if (![s->stream addStreamOutput:s type:0 sampleHandlerQueue:s->work error:NULL]) {
                s->q.failed = 1;
                return;
            }
            [s->stream startCaptureWithCompletionHandler:^(id err) { if (err) s->q.failed = 1; }];
        });
    }];
    return (__bridge_retained void *)s;
}

API int poll_window(void *handle, int frame, void *dst, int bytes) {
    CupheadWindowFrames *s = (__bridge CupheadWindowFrames *)handle;
    s->index = frame;
    return read_rgb(&s->q,dst,bytes);
}

API void close_window(void *handle) {
    CupheadWindowFrames *s = (__bridge_transfer CupheadWindowFrames *)handle;
    s->stopped = 1;
    dispatch_async(s->work, ^{
        [s->stream stopCaptureWithCompletionHandler:^(id err) { (void)s; }];
        s->stream = nil;
    });
}
