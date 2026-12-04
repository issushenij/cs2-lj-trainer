using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LJTrainer.Core
{
    public enum PhysicsMode
    {
        CKZ,        // sv_airaccelerate 100, max pre 276.0
        Vanilla     // sv_airaccelerate 12, max pre 250.0
    }

    public enum AppMode
    {
        CadenceLab,         // Mode 1: Strafe Cadence & Sync Lab
        WidthTrainer        // Mode 2: Strafe Width Consistency Hold Trainer
    }

    public enum ColorTheme
    {
        PhosphorMatrix,  // Terminal Matrix: Pure Phosphor Green (#00FF66) on Deep Carbon
        CyberCLI,        // Cyberpunk Workstation: Crisp Ice Cyan (#00E5FF) on Dark Graphite
        AmberCRT,        // Vintage Amber Terminal: Warm Amber (#FFB000) on Obsidian
        OLEDMonochrome   // Pure Black, Crisp White & Minimal Silver
    }

    public enum TrainerMode
    {
        StrafePractice     // Main Strafe Practice (Metronome toggleable ON / OFF)
    }

    public enum ReversalTriggerMode
    {
        ByMouseMovement,    // Default: Triggers when mouse changes turning direction (left <-> right)
        ByKeyPress          // Triggers when user presses opposite strafe key (A <-> D)
    }

    public enum StrafeTechnique
    {
        Classic,    // Standard 2-Key Alternating (A <-> D)
        OneKey      // One-Key Technique (Hold Anchor key + Tap opposite key)
    }

    public enum OneKeyAnchor
    {
        Auto,       // Automatically detect held base key
        HoldA,      // Anchor: Hold A, Tap: D
        HoldD       // Anchor: Hold D, Tap: A
    }

    public class AppConfig
    {
        private static readonly string ConfigFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
        private static readonly object _saveLock = new();
        private static readonly JsonSerializerOptions SaveJsonOptions = new() { WriteIndented = true };
        public static AppConfig Instance { get; set; } = new();

        public static void Load()
        {
            try
            {
                if (File.Exists(ConfigFilePath))
                {
                    string json = File.ReadAllText(ConfigFilePath);
                    var loaded = JsonSerializer.Deserialize<AppConfig>(json);
                    if (loaded != null)
                    {
                        loaded.Validate();
                        Instance = loaded;
                    }
                }
            }
            catch { }
        }

        public void Validate()
        {
            Sensitivity = float.IsFinite(Sensitivity) ? Math.Clamp(Sensitivity, 0.05f, 50.0f) : 1.0f;
            YawFactor = float.IsFinite(YawFactor) ? Math.Clamp(YawFactor, 0.001f, 0.5f) : 0.022f;
            Dpi = Math.Clamp(Dpi, 100, 32000);
            Tickrate = Tickrate <= 0 ? 128 : Math.Clamp(Tickrate, 32, 512);
            Gravity = float.IsFinite(Gravity) && Gravity > 10f ? Gravity : 800.0f;
            WishSpeed = float.IsFinite(WishSpeed) && WishSpeed > 1f ? WishSpeed : 30.0f;
            MaxSpeed = float.IsFinite(MaxSpeed) && MaxSpeed > 10f ? MaxSpeed : 250.0f;
            JumpImpulseZ = float.IsFinite(JumpImpulseZ) && JumpImpulseZ > 10f ? JumpImpulseZ : 285.0f;
            StandardAirTimeSeconds = float.IsFinite(StandardAirTimeSeconds) ? Math.Clamp(StandardAirTimeSeconds, 0.3f, 2.0f) : 0.760f;
            UiScale = float.IsFinite(UiScale) ? Math.Clamp(UiScale, 0.8f, 1.6f) : 1.50f;
            OverlayBgOpacity = 0.0f; // Mini overlay is always 100% transparent
            MiniOverlayScale = float.IsFinite(MiniOverlayScale) ? Math.Clamp(MiniOverlayScale, 0.65f, 1.60f) : 1.0f;
            OverlayTrajectoryMode = Math.Clamp(OverlayTrajectoryMode, 0, 2);
            OverlayTrajWindowW = Math.Clamp(OverlayTrajWindowW, 70, 280);
            OverlayTrajWindowH = Math.Clamp(OverlayTrajWindowH, 120, 520);
            OverlayGuideTargetDeg = float.IsFinite(OverlayGuideTargetDeg) ? Math.Clamp(OverlayGuideTargetDeg, 10.0f, 80.0f) : 35.0f;
            OverlayGuideToleranceDeg = float.IsFinite(OverlayGuideToleranceDeg) ? Math.Clamp(OverlayGuideToleranceDeg, 1.0f, 15.0f) : 4.5f;
            OverlayGuideReversalFilterDeg = float.IsFinite(OverlayGuideReversalFilterDeg) ? Math.Clamp(OverlayGuideReversalFilterDeg, 0.3f, 5.0f) : 1.2f;
            OverlayGuideIdleResetSec = float.IsFinite(OverlayGuideIdleResetSec) ? Math.Clamp(OverlayGuideIdleResetSec, 0.20f, 1.50f) : 0.55f;
            OverlayGuideVisualMode = Math.Clamp(OverlayGuideVisualMode, 0, 2);
            OverlayArFovMode = Math.Clamp(OverlayArFovMode, 0, 2);
            OverlayArBoxSize = Math.Clamp(OverlayArBoxSize, 12, 80);
            OverlayArBorderThickness = Math.Clamp(OverlayArBorderThickness, 1, 6);
            OverlayArBoxStyle = Math.Clamp(OverlayArBoxStyle, 0, 2);
            OverlayArGhostSize = Math.Clamp(OverlayArGhostSize, 4, 14);
            OverlayArOffsetY = Math.Clamp(OverlayArOffsetY, -240, 240);
            OverlayGuideBarWidth = Math.Clamp(OverlayGuideBarWidth, 140, 680);
            OverlayGuideBarThickness = Math.Clamp(OverlayGuideBarThickness, 4, 24);
            OverlayGuideIdleOpacity = float.IsFinite(OverlayGuideIdleOpacity) ? Math.Clamp(OverlayGuideIdleOpacity, 0.0f, 0.65f) : 0.20f;
            OverlayGuideActiveOpacity = float.IsFinite(OverlayGuideActiveOpacity) ? Math.Clamp(OverlayGuideActiveOpacity, 0.40f, 1.0f) : 1.0f;
            OverlayGuideGlowColorIndex = Math.Clamp(OverlayGuideGlowColorIndex, 0, 7);
            OldSchoolPaletteIndex = Math.Clamp(OldSchoolPaletteIndex, 0, 1);
            OverlayGuidePresetIndex = Math.Clamp(OverlayGuidePresetIndex, 0, 4);
            MiniOverlayScaleIndex = Math.Clamp(MiniOverlayScaleIndex, 0, 3);
            NormalWindowW = Math.Clamp(NormalWindowW, 1024, 3840);
            NormalWindowH = Math.Clamp(NormalWindowH, 700, 2160);
            MasterVolume = float.IsFinite(MasterVolume) ? Math.Clamp(MasterVolume, 0.0f, 1.0f) : 0.75f;
            SoundPresetIndex = Math.Clamp(SoundPresetIndex, 0, 15);
            TargetStrafes = Math.Clamp(TargetStrafes, 1, 20);
            CustomTargetDurationMs = float.IsFinite(CustomTargetDurationMs) ? Math.Clamp(CustomTargetDurationMs, 30.0f, 300.0f) : 95.0f;
            CustomConsoleLogPath ??= "";
        }

        public static void Save()
        {
            lock (_saveLock)
            {
                try
                {
                    Instance.Validate();
                    string json = JsonSerializer.Serialize(Instance, SaveJsonOptions);
                    string tmpPath = ConfigFilePath + ".tmp";
                    File.WriteAllText(tmpPath, json);
                    File.Move(tmpPath, ConfigFilePath, overwrite: true);
                }
                catch { }
            }
        }

        // Mouse & Input
        public bool HasAutoImportedConfig { get; set; } = false;
        public float Sensitivity { get; set; } = 1.0f;
        public float YawFactor { get; set; } = 0.022f; // CS2 standard m_yaw
        public int Dpi { get; set; } = 800;

        // Physics Settings
        public PhysicsMode Mode { get; set; } = PhysicsMode.CKZ;
        public int Tickrate { get; set; } = 128;
        public float Gravity { get; set; } = 800.0f;
        public float WishSpeed { get; set; } = 30.0f;
        public float MaxSpeed { get; set; } = 250.0f;
        public float JumpImpulseZ { get; set; } = 285.0f;
        public float StandardAirTimeSeconds { get; set; } = 0.760f; // 760 ms standard CS2 jump duration

        [JsonIgnore] public float AirAccelerate => Mode == PhysicsMode.CKZ ? 100.0f : 12.0f;
        [JsonIgnore] public float MaxPreSpeed => Mode == PhysicsMode.CKZ ? 276.0f : 250.0f;

        // Visual & UI/UX Settings
        public ColorTheme Theme { get; set; } = ColorTheme.CyberCLI;
        public int OldSchoolPaletteIndex { get; set; } = 0; // 0 = Olive 2003 (Default), 1 = OLED Mono (Minimal B&W OLED)
        public AppLanguage Language { get; set; } = AppLanguage.En; // Default: full English; toggleable to full Russian
        public TrainerMode ModeType { get; set; } = TrainerMode.StrafePractice;
        public StrafeTechnique Technique { get; set; } = StrafeTechnique.Classic;
        public OneKeyAnchor OneKeyAnchorMode { get; set; } = OneKeyAnchor.Auto;
        public bool OneKeyDualToneAudio { get; set; } = true;
        public bool MetronomeEnabled { get; set; } = false;
        public bool ShowCrtScanlines { get; set; } = false;
        public ReversalTriggerMode FreestyleTrigger { get; set; } = ReversalTriggerMode.ByMouseMovement;
        public float UiScale { get; set; } = 1.00f;
        public bool ShowTooltips { get; set; } = true;
        public bool ZenModeAutoFade { get; set; } = true;
        public bool ShowWelcomeGuideOnStartup { get; set; } = false;
        public bool MinimizeToTrayOnClose { get; set; } = true; // Minimize to system tray on [X] instead of closing
        public bool AutoCheckUpdates { get; set; } = true;
        // Mini Overlay Mode Settings
        public bool IsMiniOverlayMode { get; set; } = false;
        public int OverlayToggleHotkeyVk { get; set; } = 0x72; // Win32 Virtual-Key code for global overlay toggle (default VK_F3 = 0x72, 0 = disabled)
        public bool OverlayLightTheme { get; set; } = false; // false = Dark (white HUD), true = Light (dark HUD)
        public bool OverlayLjFaultHighlight { get; set; } = true; // Highlight key LJ fault parameters in red (Long Jumps only)
        public int OverlayTrajectoryMode { get; set; } = 0; // 0 = Embedded left of table, 1 = Detached separate window, 2 = Off
        public bool OverlayTrajClickThrough { get; set; } = false; // Lock detached trajectory window so clicks pass through
        public bool OverlayTrajAlwaysOnTop { get; set; } = false; // Keep detached trajectory visible outside Mini Overlay
        public int OverlayTrajWindowX { get; set; } = -1;
        public int OverlayTrajWindowY { get; set; } = -1;
        public int OverlayTrajWindowW { get; set; } = 104;
        public int OverlayTrajWindowH { get; set; } = 220;
        public bool OverlayGuideEnabled { get; set; } = true; // Live strafe width guide
        public int OverlayGuideVisualMode { get; set; } = 1; // 0 = Slider with squares, 1 = Glow bar (dim idle, bright on target)
        public bool OverlayGuideDetached { get; set; } = false; // Separate draggable topmost window independent of jump graph
        public bool OverlayGuideClickThrough { get; set; } = false; // Lock detached window so mouse clicks pass through to CS2
        public bool OverlayGuideAlwaysOnTop { get; set; } = true; // Keep detached guide visible even outside Mini Overlay
        public int OverlayGuideWindowX { get; set; } = -1; // -1 = auto center below crosshair
        public int OverlayGuideWindowY { get; set; } = -1;
        public bool OverlayGuideUseDecay { get; set; } = false; // Realistic 8-strafe LJ decay (50° -> 20°)
        public float OverlayGuideTargetDeg { get; set; } = 35.0f; // Fine target angle (10..80 deg)
        public float OverlayGuideToleranceDeg { get; set; } = 4.5f; // Fine hit corridor (+/-1..15 deg)
        public float OverlayGuideReversalFilterDeg { get; set; } = 1.2f; // Jitter threshold before reversal
        public float OverlayGuideIdleResetSec { get; set; } = 0.55f; // Seconds idle before resetting to 0° / S1
        public int OverlayGuideBarWidth { get; set; } = 280; // Detached bar width (140..680 px)
        public int OverlayGuideBarThickness { get; set; } = 8; // Bar thickness (4..24 px)
        public float OverlayGuideIdleOpacity { get; set; } = 0.18f; // Dim opacity when target not reached (0..0.65)
        public float OverlayGuideActiveOpacity { get; set; } = 1.00f; // Glow opacity when target reached (0.40..1.0)
        public int OverlayGuideGlowColorIndex { get; set; } = 0; // 0 = Monochrome, 1 = Green, 2 = Cyan, 3 = Gold
        public bool OverlayGuideShowOvershoot { get; set; } = true; // Red warning if turning past target + tol
        public bool OverlayGuideShowDegText { get; set; } = true; // Show live angle readout
        public bool OverlayGuideGhostPacer { get; set; } = true; // Show smooth ideal turn-speed Ghost Pacer on overlay guide
        public int OverlayArFovMode { get; set; } = 0; // Mode 2 (AR Square): 0 = 16:9 (106°), 1 = 4:3 Stretched (90°), 2 = 16:10 (100°)
        public int OverlayArBoxSize { get; set; } = 28; // Mode 2 square size in pixels (12..80)
        public int OverlayArBorderThickness { get; set; } = 2; // Mode 2 square border thickness (1..6 px)
        public int OverlayArBoxStyle { get; set; } = 0; // 0 = Full Square, 1 = Corners Only, 2 = Filled Square
        public bool OverlayArOutline { get; set; } = true; // Contrast 1px outline around square & ghost dot
        public bool OverlayArTetherLine { get; set; } = true; // Subtle 1px hairline from crosshair to square so it never gets lost
        public int OverlayArGhostSize { get; set; } = 7; // Mode 2 ghost marker size (4..14 px)
        public int OverlayArOffsetY { get; set; } = 0; // Mode 2 vertical offset from screen crosshair center (-240..+240 px)
        public int OverlayGuidePresetIndex { get; set; } = 1; // Legacy/quick preset tracker
        public float OverlayBgOpacity { get; set; } = 0.0f; // Always 0 (transparent overlay)
        public float MiniOverlayScale { get; set; } = 1.0f; // Smooth scale 0.65 .. 1.60 (set via slider in Settings)
        public int MiniOverlayScaleIndex { get; set; } = 1; // Legacy field kept for JSON compatibility
        [JsonIgnore] public int MiniWindowW => (int)MathF.Round((OverlayTrajectoryMode == 0 ? 356.0f : 276.0f) * Math.Clamp(MiniOverlayScale, 0.65f, 1.60f));
        [JsonIgnore] public int MiniWindowH => (int)MathF.Round(((OverlayGuideEnabled && !OverlayGuideDetached && OverlayGuideVisualMode != 2) ? 256.0f : 232.0f) * Math.Clamp(MiniOverlayScale, 0.65f, 1.60f));
        public int MiniWindowX { get; set; } = int.MinValue;
        public int MiniWindowY { get; set; } = int.MinValue;
        public int NormalWindowX { get; set; } = int.MinValue;
        public int NormalWindowY { get; set; } = int.MinValue;
        public int NormalWindowW { get; set; } = 1380;
        public int NormalWindowH { get; set; } = 860;
        public string CustomConsoleLogPath { get; set; } = "";
        public bool CaptureAllConsoleJumps { get; set; } = false; // Legacy alias
        public bool RecordSpectatorJumpsToProfile { get; set; } = false; // Default OFF: overlay shows all jumps, profile/logs only record your own nick (elite foreign jumps dump to pro_jumps_dump.txt)

        // Sound Settings
        public float MasterVolume { get; set; } = 0.75f;
        public bool SoundEnabled { get; set; } = true;
        public bool AnnouncerEnabled { get; set; } = true;
        public bool AudioBiofeedback { get; set; } = true;
        public bool AdaptiveAudioFeedback { get; set; } = true;
        public int SoundPresetIndex { get; set; } = 0; // 0 to 15 (16 sound presets)

        // Target Strafe Cadence Settings
        public int TargetStrafes { get; set; } = 8;
        public float CustomTargetDurationMs { get; set; } = 95.0f;
        public bool UseCustomDuration { get; set; } = false;

        [JsonIgnore]
        public float TargetStrafeDurationMs
        {
            get
            {
                if (UseCustomDuration) return Math.Clamp(CustomTargetDurationMs, 30.0f, 300.0f);
                return TargetStrafes switch
                {
                    6 => 120.0f,
                    7 => 105.0f,
                    8 => 90.0f,
                    9 => 80.0f,
                    10 => 70.0f,
                    12 => 60.0f,
                    _ => (StandardAirTimeSeconds / Math.Max(1, TargetStrafes)) * 1000.0f
                };
            }
            set
            {
                CustomTargetDurationMs = Math.Clamp(value, 30.0f, 300.0f);
                UseCustomDuration = true;
            }
        }

        [JsonIgnore]
        public int CalculatedMetronomeBpm => (int)Math.Round(60000.0f / Math.Max(15.0f, TargetStrafeDurationMs));

        /// <summary>
        /// Authentic CS2 Long Jump Strafe Count Estimator matching real KZ / LJ servers (GOKZ, SKZ, Cybershoke).
        /// Uses StandardAirTimeSeconds (default 760ms for CS2 LJ).
        /// </summary>
        public static float EstimateStrafesInJump(float strafeDurationMs)
        {
            if (strafeDurationMs <= 15.0f) return 0.0f;
            float totalAirTimeMs = Instance.StandardAirTimeSeconds * 1000.0f;
            float strafes = totalAirTimeMs / strafeDurationMs;
            return Math.Clamp(strafes, 1.0f, 16.0f);
        }
    }
}
