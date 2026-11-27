#import <Foundation/Foundation.h>
#import <GameController/GameController.h>
#import <CoreHaptics/CoreHaptics.h>
#include <string.h>
#include <stdint.h>

extern "C" {

typedef struct OpenBonkGamepadState {
    int32_t connected;
    float leftX;
    float leftY;
    float rightX;
    float rightY;
    float dpadX;
    float dpadY;
    float leftTrigger;
    float rightTrigger;
    uint32_t buttons;
} OpenBonkGamepadState;

static BOOL gObserversInstalled = NO;

static void EnsureControllerObservers(void) {
    if (gObserversInstalled) return;
    gObserversInstalled = YES;
    NSNotificationCenter* nc = [NSNotificationCenter defaultCenter];
    [nc addObserverForName:GCControllerDidConnectNotification object:nil queue:nil usingBlock:^(NSNotification* note) {
        GCController* c = (GCController*)note.object;
        NSLog(@"OpenBonkIOSControllerDidConnect: vendor=%@ category=%@ ext=%d micro=%d",
              c.vendorName, c.productCategory, c.extendedGamepad != nil, c.microGamepad != nil);
    }];
    [nc addObserverForName:GCControllerDidDisconnectNotification object:nil queue:nil usingBlock:^(NSNotification* note) {
        GCController* c = (GCController*)note.object;
        NSLog(@"OpenBonkIOSControllerDidDisconnect: vendor=%@ category=%@", c.vendorName, c.productCategory);
    }];
}

static GCController* FindActiveExtendedController(void) {
    EnsureControllerObservers();
    if (@available(iOS 14.0, *)) {
        GCController* current = [GCController current];
        if (current != nil && current.extendedGamepad != nil) {
            return current;
        }
    }
    for (GCController* controller in [GCController controllers]) {
        if (controller.extendedGamepad != nil) {
            return controller;
        }
    }
    return nil;
}

void OpenBonkIOSController_Poll(OpenBonkGamepadState* outState) {
    if (outState == NULL) return;
    memset(outState, 0, sizeof(OpenBonkGamepadState));

    GCController* controller = FindActiveExtendedController();
    if (controller == nil || controller.extendedGamepad == nil) return;

    GCExtendedGamepad* gp = controller.extendedGamepad;
    outState->connected = 1;
    outState->leftX = gp.leftThumbstick.xAxis.value;
    outState->leftY = gp.leftThumbstick.yAxis.value;
    outState->rightX = gp.rightThumbstick.xAxis.value;
    outState->rightY = gp.rightThumbstick.yAxis.value;
    outState->dpadX = gp.dpad.xAxis.value;
    outState->dpadY = gp.dpad.yAxis.value;
    outState->leftTrigger = gp.leftTrigger.value;
    outState->rightTrigger = gp.rightTrigger.value;

    uint32_t mask = 0;
    if (gp.buttonA.isPressed) mask |= (1u << 0);
    if (gp.buttonB.isPressed) mask |= (1u << 1);
    if (gp.buttonX.isPressed) mask |= (1u << 2);
    if (gp.buttonY.isPressed) mask |= (1u << 3);
    if (gp.leftShoulder.isPressed) mask |= (1u << 4);
    if (gp.rightShoulder.isPressed) mask |= (1u << 5);
    if (gp.leftTrigger.isPressed || gp.leftTrigger.value >= 0.5f) mask |= (1u << 6);
    if (gp.rightTrigger.isPressed || gp.rightTrigger.value >= 0.5f) mask |= (1u << 7);
    if (@available(iOS 12.1, *)) {
        if (gp.leftThumbstickButton != nil && gp.leftThumbstickButton.isPressed) mask |= (1u << 8);
        if (gp.rightThumbstickButton != nil && gp.rightThumbstickButton.isPressed) mask |= (1u << 9);
    }
    if (@available(iOS 13.0, *)) {
        if (gp.buttonMenu != nil && gp.buttonMenu.isPressed) mask |= (1u << 10);
        if (gp.buttonOptions != nil && gp.buttonOptions.isPressed) mask |= (1u << 11);
    }
    if (gp.dpad.up.isPressed) mask |= (1u << 12);
    if (gp.dpad.down.isPressed) mask |= (1u << 13);
    if (gp.dpad.left.isPressed) mask |= (1u << 14);
    if (gp.dpad.right.isPressed) mask |= (1u << 15);
    outState->buttons = mask;
}

int32_t OpenBonkIOSController_GetName(char* buf, int32_t bufSize) {
    if (buf == NULL || bufSize <= 0) return 0;
    buf[0] = '\0';
    GCController* controller = FindActiveExtendedController();
    if (controller == nil) return 0;
    NSString* name = controller.vendorName;
    if (name == nil || name.length == 0) name = controller.productCategory;
    if (name == nil || name.length == 0) name = @"iOS Game Controller";
    const char* utf8 = [name UTF8String];
    if (utf8 == NULL) return 0;
    strlcpy(buf, utf8, (size_t)bufSize);
    return (int32_t)strlen(buf);
}

static CHHapticEngine* gHapticEngine = nil;
static id<CHHapticPatternPlayer> gActiveHapticPlayer = nil;
static GCController* gHapticController = nil;
static BOOL gUsingDeviceHaptics = NO;
static BOOL gHapticEngineNeedsRestart = NO;

static void ConfigureHapticHandlers(CHHapticEngine* engine) {
    if (@available(iOS 13.0, *)) {
        engine.playsHapticsOnly = YES;
        engine.autoShutdownEnabled = YES;
        engine.resetHandler = ^{
            gHapticEngineNeedsRestart = YES;
        };
        engine.stoppedHandler = ^(CHHapticEngineStoppedReason reason) {
            (void)reason;
            gHapticEngineNeedsRestart = YES;
        };
    }
}

static void EnsureHapticEngine(GCController* controller) {
    if (@available(iOS 14.0, *)) {
        BOOL wantController = (controller != nil && controller.haptics != nil);
        BOOL sameSource = wantController
            ? (!gUsingDeviceHaptics && gHapticController == controller)
            : (gUsingDeviceHaptics && gHapticController == nil);

        if (gHapticEngine != nil && sameSource) {
            if (gHapticEngineNeedsRestart) {
                NSError* err = nil;
                if ([gHapticEngine startAndReturnError:&err]) {
                    gHapticEngineNeedsRestart = NO;
                }
            }
            return;
        }

        if (gHapticEngine != nil) {
            [gHapticEngine stopWithCompletionHandler:nil];
            gHapticEngine = nil;
            gHapticController = nil;
            gUsingDeviceHaptics = NO;
            gHapticEngineNeedsRestart = NO;
        }

        NSError* err = nil;
        CHHapticEngine* engine = nil;
        if (wantController) {
            engine = [controller.haptics createEngineWithLocality:GCHapticsLocalityDefault];
        } else if (CHHapticEngine.capabilitiesForHardware.supportsHaptics) {
            engine = [[CHHapticEngine alloc] initAndReturnError:&err];
        }
        if (engine == nil) return;
        ConfigureHapticHandlers(engine);
        if ([engine startAndReturnError:&err]) {
            gHapticEngine = engine;
            gHapticController = wantController ? controller : nil;
            gUsingDeviceHaptics = !wantController;
            gHapticEngineNeedsRestart = NO;
        }
    }
}

int32_t OpenBonkIOSController_HasHaptics(void) {
    if (@available(iOS 14.0, *)) {
        GCController* controller = FindActiveExtendedController();
        if (controller != nil && controller.haptics != nil) return 1;
        if (CHHapticEngine.capabilitiesForHardware.supportsHaptics) return 1;
    }
    return 0;
}

void OpenBonkIOSController_Shake(float intensity, float duration) {
    if (intensity <= 0.0f || duration <= 0.0f) return;
    if (@available(iOS 14.0, *)) {
        GCController* controller = FindActiveExtendedController();
        EnsureHapticEngine(controller);
        if (gHapticEngine == nil) return;
        if (intensity > 1.0f) intensity = 1.0f;
        if (duration > 5.0f) duration = 5.0f;
        // Scale down slightly on the iPhone's internal Taptic Engine so hits feel crisp, not overpowering.
        float effectiveIntensity = gUsingDeviceHaptics ? (intensity * 0.75f) : intensity;
        CHHapticEventParameter* pIntensity = [[CHHapticEventParameter alloc] initWithParameterID:CHHapticEventParameterIDHapticIntensity value:effectiveIntensity];
        CHHapticEventParameter* pSharpness = [[CHHapticEventParameter alloc] initWithParameterID:CHHapticEventParameterIDHapticSharpness value:0.5f];
        CHHapticEvent* event = [[CHHapticEvent alloc] initWithEventType:CHHapticEventTypeHapticContinuous
                                                             parameters:@[pIntensity, pSharpness]
                                                           relativeTime:0
                                                               duration:duration];
        NSError* err = nil;
        CHHapticPattern* pattern = [[CHHapticPattern alloc] initWithEvents:@[event] parameters:@[] error:&err];
        if (pattern != nil) {
            if (gActiveHapticPlayer != nil) {
                [gActiveHapticPlayer stopAtTime:CHHapticTimeImmediate error:nil];
                gActiveHapticPlayer = nil;
            }
            id<CHHapticPatternPlayer> player = [gHapticEngine createPlayerWithPattern:pattern error:&err];
            if (player != nil) {
                gActiveHapticPlayer = player;
                [player startAtTime:CHHapticTimeImmediate error:&err];
            }
        }
    }
}

void OpenBonkIOSController_StopShake(void) {
    if (@available(iOS 14.0, *)) {
        if (gActiveHapticPlayer != nil) {
            [gActiveHapticPlayer stopAtTime:CHHapticTimeImmediate error:nil];
            gActiveHapticPlayer = nil;
        }
    }
}

int OpenBonkIOSController_GetThermalState(void)
{
    return (int)[NSProcessInfo processInfo].thermalState;
}

int OpenBonkIOSController_IsLowPowerMode(void)
{
    return [NSProcessInfo processInfo].isLowPowerModeEnabled ? 1 : 0;
}

}
