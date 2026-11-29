using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;

internal static class IOSControllerBridge
{
#if UNITY_IOS && !UNITY_EDITOR
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeGamepadState
    {
        public int connected;
        public float leftX;
        public float leftY;
        public float rightX;
        public float rightY;
        public float dpadX;
        public float dpadY;
        public float leftTrigger;
        public float rightTrigger;
        public uint buttons;
    }

    [DllImport("__Internal")]
    private static extern void OpenBonkIOSController_Poll(out NativeGamepadState outState);

    [DllImport("__Internal")]
    private static extern int OpenBonkIOSController_GetName(byte[] buf, int bufSize);

    [DllImport("__Internal")]
    private static extern int OpenBonkIOSController_HasHaptics();

    [DllImport("__Internal")]
    private static extern void OpenBonkIOSController_Shake(float intensity, float duration);

    [DllImport("__Internal")]
    private static extern void OpenBonkIOSController_PlayHaptic(float intensity, float sharpness, float duration);

    [DllImport("__Internal")]
    private static extern void OpenBonkIOSController_StopShake();

    [DllImport("__Internal")]
    private static extern int OpenBonkIOSController_GetThermalState();

    [DllImport("__Internal")]
    private static extern int OpenBonkIOSController_IsLowPowerMode();

    private static NativeGamepadState current;
    private static uint previousButtons;
    private static int lastSampledFrame = -1;
    private static int lastConnectedState = -1;
    private static float lastConnectedRealtime = -10f;
    private static int cachedHasHaptics = -1;
    private static int desiredTargetFps = 60;
    private static int lastThermalState = -1;
    private static int appliedThrottleTier = 0; // 0=normal, 1=serious/lowpower, 2=critical
    private static float coolDownReadyTime = 0f;
    private static float nextThermalCheckTime = 0f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void InitIOSRuntime()
    {
        // Keep the display awake while playing with a USB-C / Bluetooth controller without touching the screen.
        Screen.sleepTimeout = SleepTimeout.NeverSleep;
        // Cap physics catch-up delta so brief Final Swarm frame dips cannot cause a FixedUpdate spiral.
        Time.maximumDeltaTime = 0.1f;
    }

    internal static void SetDesiredTargetFps(int fps)
    {
        desiredTargetFps = Mathf.Clamp(fps <= 0 ? 60 : fps, 30, 120);
        ApplyThermalAwareFps(true);
    }

    private static void ApplyThermalAwareFps(bool force)
    {
        float now = Time.realtimeSinceStartup;
        if (!force && now < nextThermalCheckTime) return;
        nextThermalCheckTime = now + 5f;

        int state = OpenBonkIOSController_GetThermalState();
        bool lowPower = OpenBonkIOSController_IsLowPowerMode() != 0;
        int requestedTier = state >= 3 ? 2 : (state == 2 || lowPower ? 1 : 0);

        // Step down immediately on thermal pressure; wait 60s of cool state before stepping back up (hysteresis).
        if (requestedTier > appliedThrottleTier)
        {
            appliedThrottleTier = requestedTier;
            coolDownReadyTime = now + 60f;
        }
        else if (requestedTier < appliedThrottleTier)
        {
            if (coolDownReadyTime <= 0f) coolDownReadyTime = now + 60f;
            if (now >= coolDownReadyTime)
            {
                appliedThrottleTier = requestedTier;
                coolDownReadyTime = requestedTier > 0 ? now + 60f : 0f;
            }
        }
        else
        {
            coolDownReadyTime = appliedThrottleTier > 0 ? now + 60f : 0f;
        }

        // 40 FPS divides 120 Hz ProMotion cleanly (3 refreshes/frame, no judder).
        int effective = desiredTargetFps;
        float scaleCap = 1.0f;
        if (appliedThrottleTier >= 2) { effective = Mathf.Min(desiredTargetFps, 40); scaleCap = 0.60f; }
        else if (appliedThrottleTier == 1) { effective = Mathf.Min(desiredTargetFps, 60); scaleCap = 0.65f; }

        IOSUiReadability.SetThermal3DScaleCap(scaleCap);

        if (force || state != lastThermalState || Application.targetFrameRate != effective)
        {
            if (state != lastThermalState && lastThermalState != -1)
                Debug.Log($"OpenBonkIOS thermalState={state} lowPower={lowPower} tier={appliedThrottleTier} desiredFps={desiredTargetFps} effectiveFps={effective} scaleCap={scaleCap:F2}");
            lastThermalState = state;
            Application.targetFrameRate = effective;
        }
    }

    internal static void Sample()
    {
        int frame = Time.frameCount;
        if (lastSampledFrame == frame) return;
        lastSampledFrame = frame;
        ApplyThermalAwareFps(false);
        previousButtons = current.buttons;
        OpenBonkIOSController_Poll(out current);
        if (current.connected != 0) lastConnectedRealtime = Time.realtimeSinceStartup;
        if (current.connected != lastConnectedState)
        {
            lastConnectedState = current.connected;
            cachedHasHaptics = -1;
            if (current.connected != 0)
            {
                var buf = new byte[256];
                int len = OpenBonkIOSController_GetName(buf, buf.Length);
                string name = len > 0 ? Encoding.UTF8.GetString(buf, 0, len) : "iOS Game Controller";
                Debug.Log($"OpenBonkIOSController connected: {name}");
            }
            else
            {
                Debug.Log("OpenBonkIOSController disconnected");
            }
        }
    }

    internal static bool Connected
    {
        get
        {
            Sample();
            return current.connected != 0;
        }
    }

    internal static string GetControllerName()
    {
        Sample();
        if (current.connected == 0) return null;
        var buf = new byte[256];
        int len = OpenBonkIOSController_GetName(buf, buf.Length);
        if (len <= 0) return null;
        return Encoding.UTF8.GetString(buf, 0, len);
    }

    private static int JoystickButtonIndex(KeyCode key)
    {
        int code = (int)key;
        int baseCode = (int)KeyCode.JoystickButton0;
        if (code >= baseCode && code < baseCode + 20) return code - baseCode;
        return -1;
    }

    // Never fall through to Unity's legacy Input.GetKey for JoystickButton0..19 on iOS:
    // Unity iOS uses MFi button indices (e.g. JoystickButton0=Menu, 4..7=D-pad, 10=L2),
    // which conflicts with OpenBonk's Android-style indices (0=A, 1=B, 4=LB, 5=RB, 10=Start).
    internal static bool GetKey(KeyCode key)
    {
        Sample();
        int idx = JoystickButtonIndex(key);
        if (idx >= 0)
        {
            return idx < 16 && current.connected != 0 && ((current.buttons & (1u << idx)) != 0);
        }
        return Input.GetKey(key);
    }

    internal static bool GetKeyDown(KeyCode key)
    {
        Sample();
        int idx = JoystickButtonIndex(key);
        if (idx >= 0)
        {
            if (idx >= 16 || current.connected == 0) return false;
            uint bit = 1u << idx;
            return (current.buttons & bit) != 0 && (previousButtons & bit) == 0;
        }
        return Input.GetKeyDown(key);
    }

    internal static bool GetKeyUp(KeyCode key)
    {
        Sample();
        int idx = JoystickButtonIndex(key);
        if (idx >= 0)
        {
            if (idx >= 16 || current.connected == 0) return false;
            uint bit = 1u << idx;
            return (current.buttons & bit) == 0 && (previousButtons & bit) != 0;
        }
        return Input.GetKeyUp(key);
    }

    private static float ApplyDeadZone(float value, float deadZone)
    {
        float abs = Mathf.Abs(value);
        if (abs <= deadZone) return 0f;
        float scaled = (abs - deadZone) / (1f - deadZone);
        return Mathf.Clamp(Mathf.Sign(value) * scaled, -1f, 1f);
    }

    private static float PickStronger(float a, float b) => Mathf.Abs(a) >= Mathf.Abs(b) ? a : b;

    private static float KeyboardHorizontal(bool allowAD)
    {
        float value = 0f;
        if (Input.GetKey(KeyCode.RightArrow) || (allowAD && Input.GetKey(KeyCode.D))) value += 1f;
        if (Input.GetKey(KeyCode.LeftArrow) || (allowAD && Input.GetKey(KeyCode.A))) value -= 1f;
        return value;
    }

    private static float KeyboardVertical()
    {
        float value = 0f;
        if (Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.W)) value += 1f;
        if (Input.GetKey(KeyCode.DownArrow) || Input.GetKey(KeyCode.S)) value -= 1f;
        return value;
    }

    // Never mix with Unity's legacy Input.GetAxisRaw on iOS because InputManager.asset
    // is configured with Android joystick axis numbers.
    internal static float GetAxisRaw(string axisName)
    {
        Sample();
        bool hasPad = current.connected != 0;

        switch (axisName)
        {
            case "NativeStickMoveHorizontal":
                return hasPad ? current.leftX : 0f;
            case "NativeStickMoveVertical":
                return hasPad ? current.leftY : 0f;
            case "ControllerLookHorizontal":
                return hasPad ? ApplyDeadZone(current.rightX, 0.18f) : 0f;
            case "ControllerLookVertical":
                return hasPad ? ApplyDeadZone(-current.rightY, 0.18f) : 0f;
            case "NativeAimTrigger":
                return hasPad ? current.leftTrigger : 0f;
            case "NativeMapTrigger":
                return hasPad ? current.rightTrigger : 0f;
            case "Horizontal":
            case "NativeMoveHorizontal":
            {
                float gc = hasPad ? PickStronger(ApplyDeadZone(current.leftX, 0.25f), current.dpadX) : 0f;
                return PickStronger(gc, KeyboardHorizontal(true));
            }
            case "NativeChestHorizontal":
            {
                float gc = hasPad ? PickStronger(ApplyDeadZone(current.leftX, 0.25f), current.dpadX) : 0f;
                return PickStronger(gc, KeyboardHorizontal(false));
            }
            case "Vertical":
            case "NativeMoveVertical":
            {
                float gc = hasPad ? PickStronger(ApplyDeadZone(current.leftY, 0.25f), current.dpadY) : 0f;
                return PickStronger(gc, KeyboardVertical());
            }
            default:
                try { return Input.GetAxisRaw(axisName); } catch { return 0f; }
        }
    }

    internal static float GetAxis(string axisName) => GetAxisRaw(axisName);

    internal static bool TouchOverlayActive
    {
        get
        {
            Sample();
            if (current.connected != 0) return false;
            // 0.75s debounce prevents brief USB-C reconnect glitches from flashing touch buttons on screen.
            return (Time.realtimeSinceStartup - lastConnectedRealtime) >= 0.75f;
        }
    }

    internal static bool HasHaptics()
    {
        if (cachedHasHaptics < 0) cachedHasHaptics = OpenBonkIOSController_HasHaptics();
        return cachedHasHaptics != 0;
    }

    internal static void Shake(float intensity, float duration) => OpenBonkIOSController_Shake(intensity, duration);
    internal static void PlayHaptic(float intensity, float sharpness, float duration) => OpenBonkIOSController_PlayHaptic(intensity, sharpness, duration);
    internal static void StopShake() => OpenBonkIOSController_StopShake();
#endif
}
