// macOS App Nap keeper for DonkeySim standalone builds.
//
// Standalone build command (arm64 + x86_64 universal dylib, Foundation only):
//   xcrun clang++ -std=c++17 -fobjc-arc -dynamiclib -O2 \
//     -arch arm64 -arch x86_64 -mmacosx-version-min=11.0 \
//     tools/mac_background_keeper/MacBackgroundKeeper.mm \
//     -framework Foundation \
//     -install_name @rpath/libMacBackgroundKeeper.dylib \
//     -o sdsim/Assets/Plugins/libMacBackgroundKeeper.dylib
//
// DllImport name in C# is "MacBackgroundKeeper" -> libMacBackgroundKeeper.dylib.
// Note: NSProcessInfo has no setActivityOptions: API in the SDK; options are
// passed directly to -beginActivityWithOptions:reason:.

#import <Foundation/Foundation.h>
#include <pthread.h>
#include <atomic>
#include <stdio.h>

typedef void (*MacBackgroundKeeperPauseCallback)(int paused);

static pthread_mutex_t s_mutex = PTHREAD_MUTEX_INITIALIZER;
static id<NSObject> s_activity = nil;
static BOOL s_observersRegistered = NO;
static std::atomic<MacBackgroundKeeperPauseCallback> s_pauseCallback{nullptr};

static void RegisterObserversLocked(void)
{
    if (s_observersRegistered)
        return;
    s_observersRegistered = YES;

    NSNotificationCenter *center = [NSNotificationCenter defaultCenter];
    // queue:nil delivers synchronously on the posting (main) thread; passing
    // mainQueue would enqueue asynchronously and risk post-shutdown calls.
    [center addObserverForName:@"NSApplicationWillResignActiveNotification"
                        object:nil
                         queue:nil
                    usingBlock:^(NSNotification *note) {
                        MacBackgroundKeeperPauseCallback cb = s_pauseCallback.load();
                        if (cb)
                            cb(1);
                    }];
    [center addObserverForName:@"NSApplicationDidBecomeActiveNotification"
                        object:nil
                         queue:nil
                    usingBlock:^(NSNotification *note) {
                        MacBackgroundKeeperPauseCallback cb = s_pauseCallback.load();
                        if (cb)
                            cb(0);
                    }];
}

extern "C" {

__attribute__((visibility("default")))
int MacBackgroundKeeper_Start(void)
{
    pthread_mutex_lock(&s_mutex);
    if (s_activity != nil)
    {
        pthread_mutex_unlock(&s_mutex);
        return 1;
    }

    RegisterObserversLocked();

    NSActivityOptions options = NSActivityUserInitiated | NSActivityLatencyCritical;
    id<NSObject> token = [[NSProcessInfo processInfo]
        beginActivityWithOptions:options
                          reason:@"DonkeySim telemetry/physics background keep-alive"];
    if (token != nil)
        s_activity = token;

    pthread_mutex_unlock(&s_mutex);

    if (token != nil)
    {
        fprintf(stderr, "[MacBackgroundKeeper] native NSProcessInfo activity started (UserInitiated|LatencyCritical, options=0x%llx)\n",
                (unsigned long long)options);
        return 1;
    }

    fprintf(stderr, "[MacBackgroundKeeper] ERROR: beginActivityWithOptions returned nil\n");
    return 0;
}

__attribute__((visibility("default")))
int MacBackgroundKeeper_Stop(void)
{
    pthread_mutex_lock(&s_mutex);
    id<NSObject> token = s_activity;
    s_activity = nil;
    if (token != nil)
        [[NSProcessInfo processInfo] endActivity:token];
    pthread_mutex_unlock(&s_mutex);

    if (token != nil)
        fprintf(stderr, "[MacBackgroundKeeper] native NSProcessInfo activity ended\n");
    return 1;
}

__attribute__((visibility("default")))
int MacBackgroundKeeper_IsActive(void)
{
    pthread_mutex_lock(&s_mutex);
    int active = (s_activity != nil) ? 1 : 0;
    pthread_mutex_unlock(&s_mutex);
    return active;
}

__attribute__((visibility("default")))
int MacBackgroundKeeper_SetPauseCallback(MacBackgroundKeeperPauseCallback cb)
{
    s_pauseCallback.store(cb);
    return 1;
}

}
