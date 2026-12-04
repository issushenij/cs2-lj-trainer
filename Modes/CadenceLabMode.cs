using System;
using System.Collections.Generic;
using System.Numerics;
using Raylib_cs;
using LJTrainer.Core;
using LJTrainer.UI;

namespace LJTrainer.Modes
{
    public struct TrailPoint
    {
        public Vector2 Pos;
        public float Age;
        public float Smoothness;
        public Color Col;
    }

    public struct ReversalParticle
    {
        public Vector2 Pos;
        public Vector2 Vel;
        public float Life;
        public Color Col;
    }

    public class CompletedStrafeRecord
    {
        public int Index;
        public string Key = "";
        public float DurationMs;
        public float TargetDurationMs;
        public float AngleWidthDeg;
        public float SyncPct;
        public float BadAnglesPct;
        public float OverlapMs;
        public float DeadAirMs;
        public float EstGain;
        public float EstLoss;
        public bool IsOptimalAngle;
        public bool IsOptimalPace;
        public bool IsOneKey;
        public bool IsTapPhase;
        public float ReversalLagMs;
    }

    public class CadenceLabMode
    {
        public bool ShowHistoryModal { get; set; } = false;
        public bool IsTrainingRunning { get; set; } = false;

        // Follower Ball state
        private Vector2 _ballPos;
        private readonly List<TrailPoint> _trail = new();
        private const int MaxTrailPoints = 75;
        private readonly List<ReversalParticle> _particles = new();

        // Active Strafe Tracking State
        private int _totalStrafesCompleted = 0;
        private int _perfectStreak = 0;
        private int _bestStreak = 0;
        private float _currentStrafeTimer = 0.0f;
        private float _currentStrafeAccumAngle = 0.0f;
        private int _currentStrafeSyncTicks = 0;
        private int _currentStrafeBadTicks = 0;
        private int _currentStrafeTotalTicks = 0;
        private float _currentStrafeGain = 0.0f;
        private float _currentStrafeLoss = 0.0f;
        private bool? _currentStrafeIsRight = null;
        private float _lastReversalBallX = 0.0f;

        // One-Key Real-time Analytics & Diagnostics
        private int _pressSyncTicks = 0;
        private int _pressTotalTicks = 0;
        private int _releaseSyncTicks = 0;
        private int _releaseTotalTicks = 0;
        private float _anchorTimeMs = 0.0f;
        private float _tapTimeMs = 0.0f;
        private float _anchorLostAnim = 0.0f;
        private int _anchorLostCount = 0;

        public float OneKeyPressSyncPct => _pressTotalTicks > 0 ? (float)_pressSyncTicks / _pressTotalTicks * 100.0f : 0.0f;
        public float OneKeyReleaseSyncPct => _releaseTotalTicks > 0 ? (float)_releaseSyncTicks / _releaseTotalTicks * 100.0f : 0.0f;
        public float OneKeyTapDutyPct
        {
            get
            {
                float total = _anchorTimeMs + _tapTimeMs;
                return total > 0.0f ? (_tapTimeMs / total * 100.0f) : 50.0f;
            }
        }
        public float OneKeyAnchorDutyPct => 100.0f - OneKeyTapDutyPct;

        // Screen Edge Glow Gradient Vignette State (Left & Right Reversal Feedback)
        private float _leftEdgeGlowAlpha = 0.0f;
        private Color _leftEdgeGlowColor = Theme.NeonGreen;
        private float _rightEdgeGlowAlpha = 0.0f;
        private Color _rightEdgeGlowColor = Theme.NeonGreen;

        // Reversal Overlap & Dead Air micro-detectors
        private float _lastOverlapTimer = 0.0f;
        private float _lastDeadAirTimer = 0.0f;
        private string _reversalFeedbackText = "";
        private Color _reversalFeedbackCol = Theme.NeonGreen;
        private float _reversalFeedbackAnim = 0.0f;

        // Pending tooltip for top-most deferred render
        private (int x, int y, string title, string desc, string bench)? _pendingTooltip = null;

        // Real-Time Intelligent Strafe Sync Coach / Advisor State
        private string _coachAdviceCurrent = "";
        private string _coachAdviceTarget = "";
        private Color _coachAdviceColor = Theme.HudMuted;
        private Color _coachAdviceTargetColor = Theme.HudMuted;
        private float _coachFadeAlpha = 1.0f;
        private float _coachUpdateTimer = 0.0f;
        private AppLanguage _lastCoachLang = AppLanguage.En;

        // Frame-rate independent angular velocity state (deg/s) for jerk computation
        private float _prevYawRate = 0.0f;

        // History of completed strafes
        private readonly List<CompletedStrafeRecord> _recentStrafes = new();
        public IReadOnlyList<CompletedStrafeRecord> RecentStrafes => _recentStrafes;
        private const int MaxStrafeHistory = 30;
        private float _historyScrollY = 0.0f;

        // Active Rolling Sync buffer with O(1) running true count
        private readonly Queue<bool> _activeSyncBuffer = new();
        private int _syncBufferTrueCount = 0;
        private float _liveRollingSyncPct = 0.0f;
        private float _smoothedAvgSync = 0.0f;

        // Idle / Stray Mouse Movement Filter
        private float _timeSinceLastMovementKey = 0.0f;
        private bool _currentStrafeHadMovementKey = false;
        private bool _isIdleStandby = false;
        public bool IsIdleStandby => _isIdleStandby;

        // Metronome Oscillator & Freestyle duration state
        private float _metroTimer = 0.0f;
        private bool _metroSideRight = false;
        private float _metroPulseAnim = 0.0f;
        private float _freestyleAvgStrafeDurationMs = 95.0f;

        // Spring animation state for WASD keys
        private float _keyAnimW = 0.0f;
        private float _keyAnimA = 0.0f;
        private float _keyAnimS = 0.0f;
        private float _keyAnimD = 0.0f;
        private float _keyAnimDuck = 0.0f;
        private float _keyAnimJump = 0.0f;

        // Zen Mode Auto-fade
        private float _zenFadeAlpha = 1.0f;

        public CadenceLabMode()
        {
            _ballPos = Vector2.Zero;
        }

        public void Reset()
        {
            int sw = Raylib.GetScreenWidth();
            int sh = Raylib.GetScreenHeight();
            _ballPos = sw > 0 && sh > 0 ? new Vector2(sw / 2.0f, sh * 0.34f) : new Vector2(690, 300);

            _totalStrafesCompleted = 0;
            _perfectStreak = 0;
            _bestStreak = 0;
            _currentStrafeTimer = 0.0f;
            _currentStrafeAccumAngle = 0.0f;
            _currentStrafeSyncTicks = 0;
            _currentStrafeBadTicks = 0;
            _currentStrafeTotalTicks = 0;
            _currentStrafeGain = 0.0f;
            _currentStrafeLoss = 0.0f;
            _currentStrafeIsRight = null;
            _lastReversalBallX = 0.0f;
            _prevYawRate = 0.0f;
            _pressSyncTicks = 0;
            _pressTotalTicks = 0;
            _releaseSyncTicks = 0;
            _releaseTotalTicks = 0;
            _anchorTimeMs = 0.0f;
            _tapTimeMs = 0.0f;
            _anchorLostAnim = 0.0f;
            _anchorLostCount = 0;
            _lastOverlapTimer = 0.0f;
            _lastDeadAirTimer = 0.0f;
            _timeSinceLastMovementKey = 0.0f;
            _currentStrafeHadMovementKey = false;
            _isIdleStandby = false;
            _recentStrafes.Clear();
            _historyScrollY = 0.0f;
            _activeSyncBuffer.Clear();
            _syncBufferTrueCount = 0;
            _liveRollingSyncPct = 0.0f;
            _smoothedAvgSync = 0.0f;
            _metroTimer = 0.0f;
            _metroPulseAnim = 0.0f;
            _trail.Clear();
            _particles.Clear();
            _reversalFeedbackText = "";
            _reversalFeedbackAnim = 0.0f;
            _leftEdgeGlowAlpha = 0.0f;
            _rightEdgeGlowAlpha = 0.0f;
            _coachAdviceCurrent = "";
            _coachAdviceTarget = "";
            _coachAdviceColor = Theme.HudMuted;
            _coachAdviceTargetColor = Theme.HudMuted;
            _coachFadeAlpha = 1.0f;
            _coachUpdateTimer = 5.0f;
        }

        private float GetRecentAverage(Func<CompletedStrafeRecord, float> selector, int maxCount = int.MaxValue)
        {
            int count = Math.Min(_recentStrafes.Count, maxCount);
            if (count == 0) return 0.0f;
            float sum = 0.0f;
            for (int i = 0; i < count; i++) sum += selector(_recentStrafes[i]);
            return sum / count;
        }

        public void Update(float frameDt)
        {
            var inp = InputManager.Instance;
            var cfg = AppConfig.Instance;
            float safeDt = Math.Clamp(frameDt, 0.0005f, 0.1f);

            int screenW = Raylib.GetScreenWidth();
            int screenH = Raylib.GetScreenHeight();

            if (_ballPos == Vector2.Zero && screenW > 0 && screenH > 0)
            {
                _ballPos = new Vector2(screenW / 2.0f, screenH * 0.34f);
            }

            if (inp.KeyRestart)
            {
                Reset();
                return;
            }

            // Frame-rate independent key spring animations & visual decay (always active for crisp UI feel)
            float keySmooth = 1.0f - MathF.Exp(-26.0f * safeDt);
            _keyAnimW    += ((inp.KeyW    ? 1.0f : 0.0f) - _keyAnimW)    * keySmooth;
            _keyAnimA    += ((inp.KeyA    ? 1.0f : 0.0f) - _keyAnimA)    * keySmooth;
            _keyAnimS    += ((inp.KeyS    ? 1.0f : 0.0f) - _keyAnimS)    * keySmooth;
            _keyAnimD    += ((inp.KeyD    ? 1.0f : 0.0f) - _keyAnimD)    * keySmooth;
            _keyAnimDuck += ((inp.KeyDuck ? 1.0f : 0.0f) - _keyAnimDuck) * keySmooth;
            _keyAnimJump += ((inp.KeyJump ? 1.0f : 0.0f) - _keyAnimJump) * keySmooth;

            _metroPulseAnim       = MathF.Max(0.0f, _metroPulseAnim - safeDt * 6.0f);
            _anchorLostAnim       = MathF.Max(0.0f, _anchorLostAnim - safeDt * 2.0f);
            _reversalFeedbackAnim = MathF.Max(0.0f, _reversalFeedbackAnim - safeDt * 0.8f);
            _leftEdgeGlowAlpha    = MathF.Max(0.0f, _leftEdgeGlowAlpha - safeDt * 1.5f);
            _rightEdgeGlowAlpha   = MathF.Max(0.0f, _rightEdgeGlowAlpha - safeDt * 1.5f);

            // Update trail ages & reversal particles
            for (int i = 0; i < _trail.Count; i++)
            {
                var tp = _trail[i];
                tp.Age += safeDt;
                _trail[i] = tp;
            }
            for (int i = _particles.Count - 1; i >= 0; i--)
            {
                var p = _particles[i];
                p.Pos += p.Vel * safeDt;
                p.Life -= safeDt * 2.5f;
                if (p.Life <= 0.0f) _particles.RemoveAt(i);
                else _particles[i] = p;
            }

            // Smooth advice text crossfade
            if (!string.IsNullOrEmpty(_coachAdviceTarget) && _coachAdviceTarget != _coachAdviceCurrent)
            {
                _coachFadeAlpha = MathF.Max(0.0f, _coachFadeAlpha - safeDt * 2.5f);
                if (_coachFadeAlpha <= 0.02f)
                {
                    _coachAdviceCurrent = _coachAdviceTarget;
                    _coachAdviceColor = _coachAdviceTargetColor;
                }
            }
            else
            {
                _coachFadeAlpha = MathF.Min(1.0f, _coachFadeAlpha + safeDt * 2.5f);
            }

            // Pause / Unlocked Cursor Guard: do NOT accumulate strafe ticks, timers, or move ball while paused
            if (!IsTrainingRunning || !inp.CursorLocked)
            {
                _metroTimer = 0.0f;
                _prevYawRate = 0.0f;
                float zenRestore = 1.0f - MathF.Exp(-8.0f * safeDt);
                _zenFadeAlpha += (1.0f - _zenFadeAlpha) * zenRestore;
                return;
            }

            bool runMetronome = cfg.MetronomeEnabled;
            bool isOneKey = cfg.Technique == StrafeTechnique.OneKey;
            float beatInterval = MathF.Max(0.03f, cfg.TargetStrafeDurationMs / 1000.0f);

            // Metronome pacing timer
            if (runMetronome)
            {
                _metroTimer += safeDt;
                if (_metroTimer >= beatInterval)
                {
                    _metroTimer -= beatInterval;
                    _metroSideRight = !_metroSideRight;
                    _metroPulseAnim = 1.0f;

                    if (cfg.SoundEnabled)
                    {
                        bool isTapSide = isOneKey ? (_metroSideRight == (inp.OneKeyAnchorKey != 'D')) : _metroSideRight;
                        AudioEngine.PlayMetronomeTick(cfg.SoundPresetIndex, _metroSideRight, isOneKey, isTapSide);
                    }
                }
            }
            else
            {
                _metroTimer = 0.0f;
            }

            // CS2 Mouse Delta (Degrees)
            float deltaYaw = inp.DeltaYawDegrees;
            float rawDeltaX = inp.RawDeltaX;

            // Move free follower ball on screen using CS2 angular yaw / pitch mapping
            float fovDegrees = 90.0f;
            float pxPerDegreeX = (screenW * 0.95f) / fovDegrees;
            float pxPerDegreeY = (screenH * 0.85f) / 70.0f;
            float ballDeltaX = deltaYaw * pxPerDegreeX;
            float ballDeltaY = -inp.DeltaPitchDegrees * pxPerDegreeY;

            _ballPos.X = Math.Clamp(_ballPos.X + ballDeltaX, 30.0f, Math.Max(31.0f, screenW - 30.0f));
            _ballPos.Y = Math.Clamp(_ballPos.Y + ballDeltaY, 60.0f, Math.Max(61.0f, screenH - 50.0f));

            // Strafe Key Engagement (only A/D count for strafe engagement, not Jump/Duck)
            bool isKeyEngaged = inp.KeyA || inp.KeyD;
            if (isKeyEngaged)
            {
                _timeSinceLastMovementKey = 0.0f;
                _currentStrafeHadMovementKey = true;
                _isIdleStandby = false;
            }
            else
            {
                _timeSinceLastMovementKey += safeDt;
                if (_timeSinceLastMovementKey > 1.8f)
                {
                    _isIdleStandby = true;
                }
            }

            // Overlap & Dead Air micro-detection
            bool isOverlap = isOneKey ? false : (inp.KeyA && inp.KeyD);
            bool isDeadAir = !inp.EffectiveKeyA && !inp.EffectiveKeyD && (MathF.Abs(deltaYaw) > 0.015f || MathF.Abs(rawDeltaX) > 0.5f);

            if (isOverlap && !_isIdleStandby) _lastOverlapTimer += safeDt * 1000.0f;
            if (isDeadAir && !_isIdleStandby) _lastDeadAirTimer += safeDt * 1000.0f;

            // One-Key Anchor lost warning
            if (isOneKey && inp.OneKeyAnchorLost)
            {
                _anchorLostAnim = 1.0f;
                _anchorLostCount++;
            }

            // Frame-rate independent angular velocity (deg/s) & jerk (deg/s^2)
            float yawRate = deltaYaw / safeDt;
            float yawAccel = MathF.Abs(yawRate - _prevYawRate) / safeDt;
            _prevYawRate = yawRate;

            bool isMovingLeft = deltaYaw < -0.015f || rawDeltaX < -0.5f;
            bool isMovingRight = deltaYaw > 0.015f || rawDeltaX > 0.5f;
            bool hasActiveInput = inp.KeyA || inp.KeyD || inp.EffectiveKeyA || inp.EffectiveKeyD || (MathF.Abs(deltaYaw) > 0.015f && !_isIdleStandby);

            // Sync Condition (Calculated with Virtual SOCD / Effective Keys)
            bool isSync = (inp.EffectiveKeyA && !inp.EffectiveKeyD && isMovingLeft) ||
                          (inp.EffectiveKeyD && !inp.EffectiveKeyA && isMovingRight);

            // Bad Angle / Sudden Jerk check (frame-rate independent)
            bool isSuddenJerk = yawAccel > 22000.0f && MathF.Abs(deltaYaw) > 1.2f;
            bool isBadAngle = isSuddenJerk || (inp.EffectiveKeyA && isMovingRight) || (inp.EffectiveKeyD && isMovingLeft) || isOverlap;

            // Track One-Key Press vs Release Sync and Phase Durations
            if (isOneKey && hasActiveInput)
            {
                if (inp.OneKeyTapDown)
                {
                    _tapTimeMs += safeDt * 1000.0f;
                    _pressTotalTicks++;
                    if (isSync) _pressSyncTicks++;
                }
                else if (inp.OneKeyAnchorHeld)
                {
                    _anchorTimeMs += safeDt * 1000.0f;
                    _releaseTotalTicks++;
                    if (isSync) _releaseSyncTicks++;
                }
            }

            // Smoothness Score: 1.0 (smooth harmonic motion) down to 0.0 (jerky/desync)
            float smoothness = isSync ? Math.Clamp(1.0f - (yawAccel / 28000.0f), 0.25f, 1.0f) : 0.0f;

            // Determine Trail Color
            Color trailCol;
            if (isBadAngle || (!isSync && hasActiveInput))
                trailCol = Theme.NeonRed;
            else if (smoothness >= 0.75f)
                trailCol = Theme.NeonGreen;
            else if (smoothness >= 0.40f)
                trailCol = Theme.NeonCyan;
            else
                trailCol = Theme.NeonGold;

            // Add point to trail
            if (hasActiveInput || _trail.Count == 0 || Vector2.Distance(_ballPos, _trail[0].Pos) > 4.0f)
            {
                _trail.Insert(0, new TrailPoint
                {
                    Pos = _ballPos,
                    Age = 0.0f,
                    Smoothness = smoothness,
                    Col = trailCol
                });

                if (_trail.Count > MaxTrailPoints)
                {
                    _trail.RemoveAt(_trail.Count - 1);
                }
            }

            // Update active rolling sync buffer in O(1)
            if (hasActiveInput)
            {
                _activeSyncBuffer.Enqueue(isSync);
                if (isSync) _syncBufferTrueCount++;
                if (_activeSyncBuffer.Count > 160)
                {
                    if (_activeSyncBuffer.Dequeue()) _syncBufferTrueCount--;
                }
            }

            if (_activeSyncBuffer.Count > 0)
            {
                _liveRollingSyncPct = (float)_syncBufferTrueCount / _activeSyncBuffer.Count * 100.0f;
            }
            else if (_recentStrafes.Count > 0)
            {
                _liveRollingSyncPct = GetRecentAverage(s => s.SyncPct);
            }

            float targetAvgSync = _recentStrafes.Count > 0 ? GetRecentAverage(s => s.SyncPct) : _liveRollingSyncPct;
            float avgSmooth = 1.0f - MathF.Exp(-8.0f * safeDt);
            _smoothedAvgSync += (targetAvgSync - _smoothedAvgSync) * avgSmooth;

            // Physical CS2 Air Acceleration Gain & Loss Calculation (Source Engine scalar formula)
            float tickrate = MathF.Max(64.0f, cfg.Tickrate);
            float tickDt = 1.0f / tickrate;
            float nominalAirAccel = cfg.AirAccelerate; // 100 in CKZ, 12 in Vanilla
            const float wishSpeed = 30.0f;
            const float refSpeed = 290.0f;
            float accelStep = MathF.Min(wishSpeed, nominalAirAccel * wishSpeed * tickDt);
            float maxGainPerTick = MathF.Max(0.0f, MathF.Sqrt(refSpeed * refSpeed + 2.0f * accelStep * wishSpeed - accelStep * accelStep) - refSpeed);

            if (isSync && MathF.Abs(deltaYaw) > 0.015f)
            {
                // Optimal angular turn rate in CS2 LJ at ~290-330 u/s is ~320-380 deg/s
                float absRate = MathF.Abs(yawRate);
                float angleEff = Math.Clamp(1.0f - MathF.Abs(absRate - 340.0f) / 480.0f, 0.35f, 1.0f);
                float tickGain = maxGainPerTick * angleEff * (safeDt / tickDt);
                _currentStrafeGain += Math.Clamp(tickGain, 0.0f, 3.0f);
            }
            else if (hasActiveInput)
            {
                float tickLoss = 0.0f;
                if ((inp.EffectiveKeyA && isMovingRight) || (inp.EffectiveKeyD && isMovingLeft))
                    tickLoss += 0.22f * (nominalAirAccel / 100.0f);
                if (isOverlap)
                    tickLoss += 0.18f;
                if (_currentStrafeAccumAngle > 40.0f)
                    tickLoss += 0.08f;
                if (isDeadAir)
                    tickLoss += 0.03f;

                _currentStrafeLoss += tickLoss * (safeDt * 128.0f);
            }

            // Direction reversal state detection based on User Setting
            bool? dirNow = null;
            if (cfg.FreestyleTrigger == ReversalTriggerMode.ByMouseMovement)
            {
                if (deltaYaw > 0.030f || rawDeltaX > 0.5f) dirNow = true;        // Right
                else if (deltaYaw < -0.030f || rawDeltaX < -0.5f) dirNow = false; // Left
                else dirNow = _currentStrafeIsRight;
            }
            else // ByKeyPress
            {
                if (inp.EffectiveKeyD && !inp.EffectiveKeyA) dirNow = true;        // Right
                else if (inp.EffectiveKeyA && !inp.EffectiveKeyD) dirNow = false; // Left
                else dirNow = _currentStrafeIsRight;
            }

            if (_currentStrafeIsRight == null && dirNow != null)
            {
                _currentStrafeIsRight = dirNow;
                _lastReversalBallX = _ballPos.X;
                _currentStrafeTimer = 0.0f;
                _currentStrafeAccumAngle = 0.0f;
                _currentStrafeSyncTicks = 0;
                _currentStrafeBadTicks = 0;
                _currentStrafeTotalTicks = 0;
                _currentStrafeGain = 0.0f;
                _currentStrafeLoss = 0.0f;
                _lastOverlapTimer = 0.0f;
                _lastDeadAirTimer = 0.0f;
                _currentStrafeHadMovementKey = isKeyEngaged;

                if (!runMetronome && cfg.SoundEnabled)
                {
                    bool isTapSide = isOneKey ? (dirNow.Value == (inp.OneKeyAnchorKey != 'D')) : dirNow.Value;
                    AudioEngine.PlayMetronomeTick(cfg.SoundPresetIndex, dirNow.Value, isOneKey, isTapSide);
                }
            }
            else if (_currentStrafeIsRight != null && dirNow != null && dirNow != _currentStrafeIsRight)
            {
                if (!runMetronome && cfg.SoundEnabled)
                {
                    bool isTapSide = isOneKey ? (dirNow.Value == (inp.OneKeyAnchorKey != 'D')) : dirNow.Value;
                    AudioEngine.PlayMetronomeTick(cfg.SoundPresetIndex, dirNow.Value, isOneKey, isTapSide);
                    _metroPulseAnim = 1.0f;
                }

                // Strafe completed only if A/D keys were engaged during this strafe
                bool validStrafeEngagement = _currentStrafeHadMovementKey && !_isIdleStandby && _currentStrafeAccumAngle >= 10.0f;
                if (_currentStrafeTotalTicks >= 3 && validStrafeEngagement)
                {
                    _totalStrafesCompleted++;
                    float durMs = _currentStrafeTimer * 1000.0f;
                    _freestyleAvgStrafeDurationMs += (durMs - _freestyleAvgStrafeDurationMs) * 0.30f;
                    float targetDurMs = cfg.TargetStrafeDurationMs;
                    float syncPct = (float)_currentStrafeSyncTicks / _currentStrafeTotalTicks * 100.0f;
                    float badPct = (float)_currentStrafeBadTicks / _currentStrafeTotalTicks * 100.0f;
                    float widthDeg = _currentStrafeAccumAngle;

                    bool isOptimalAngle = widthDeg >= 26.0f && widthDeg <= 42.0f;
                    bool isOptimalPace = !runMetronome || MathF.Abs(durMs - targetDurMs) <= 25.0f;

                    if (isOptimalAngle && isOptimalPace && syncPct >= 75.0f && (isOneKey || _lastOverlapTimer <= 5.0f))
                    {
                        _perfectStreak++;
                        if (_perfectStreak > _bestStreak) _bestStreak = _perfectStreak;
                    }
                    else
                    {
                        _perfectStreak = 0;
                    }

                    // Reversal diagnostic feedback
                    bool isTapStrafe = isOneKey && (_currentStrafeIsRight == (inp.OneKeyAnchorKey != 'D'));
                    if (isOneKey)
                    {
                        if (_anchorLostAnim > 0.05f || !inp.OneKeyAnchorHeld)
                        {
                            _reversalFeedbackText = $"[ANCHOR LOST: HOLD {inp.OneKeyAnchorKey} STEADY]";
                            _reversalFeedbackCol = Theme.NeonRed;
                        }
                        else if (_lastDeadAirTimer > 16.0f)
                        {
                            _reversalFeedbackText = isTapStrafe ? $"[PRESS LAG: +{_lastDeadAirTimer:F0}ms]" : $"[RELEASE LAG: +{_lastDeadAirTimer:F0}ms]";
                            _reversalFeedbackCol = Theme.NeonGold;
                        }
                        else
                        {
                            _reversalFeedbackText = isTapStrafe ? "[CLEAN TAP PRESS]" : "[CLEAN TAP RELEASE]";
                            _reversalFeedbackCol = Theme.NeonGreen;
                        }
                    }
                    else
                    {
                        if (_lastOverlapTimer > 8.0f)
                        {
                            _reversalFeedbackText = $"[OVERLAP: {_lastOverlapTimer:F0}ms SPEED DROP]";
                            _reversalFeedbackCol = Theme.NeonRed;
                        }
                        else if (_lastDeadAirTimer > 18.0f)
                        {
                            _reversalFeedbackText = $"[DEAD AIR: {_lastDeadAirTimer:F0}ms DELAY]";
                            _reversalFeedbackCol = Theme.NeonGold;
                        }
                        else
                        {
                            _reversalFeedbackText = "[CLEAN REVERSAL SWITCH]";
                            _reversalFeedbackCol = Theme.NeonGreen;
                        }
                    }
                    _reversalFeedbackAnim = 1.0f;

                    // Trigger edge indicator on the completed side
                    Color edgeCol = (isOptimalAngle && syncPct >= 75.0f && (isOneKey || _lastOverlapTimer <= 5.0f))
                        ? Theme.NeonGreen
                        : (widthDeg < 25.0f ? Theme.NeonCyan : Theme.NeonRed);
                    if (_currentStrafeIsRight == false)
                    {
                        _leftEdgeGlowColor = edgeCol;
                        _leftEdgeGlowAlpha = 1.0f;
                    }
                    else
                    {
                        _rightEdgeGlowColor = edgeCol;
                        _rightEdgeGlowAlpha = 1.0f;
                    }

                    // 3-Tier Biofeedback
                    AudioEngine.BiofeedbackTier bioTier;
                    if (syncPct >= 80.0f && (isOneKey || _lastOverlapTimer <= 5.0f) && isOptimalAngle)
                        bioTier = AudioEngine.BiofeedbackTier.Clean;
                    else if (syncPct >= 65.0f && (isOneKey || _lastOverlapTimer <= 16.0f))
                        bioTier = AudioEngine.BiofeedbackTier.MinorDesync;
                    else
                        bioTier = AudioEngine.BiofeedbackTier.HardError;

                    if (cfg.AudioBiofeedback)
                    {
                        AudioEngine.PlayBiofeedback(bioTier);
                    }

                    SpawnReversalParticles(_ballPos, _reversalFeedbackCol);

                    _recentStrafes.Insert(0, new CompletedStrafeRecord
                    {
                        Index = _totalStrafesCompleted,
                        Key = _currentStrafeIsRight == true ? "D" : "A",
                        DurationMs = durMs,
                        TargetDurationMs = targetDurMs,
                        AngleWidthDeg = widthDeg,
                        SyncPct = syncPct,
                        BadAnglesPct = badPct,
                        OverlapMs = isOneKey ? 0.0f : _lastOverlapTimer,
                        DeadAirMs = _lastDeadAirTimer,
                        EstGain = _currentStrafeGain,
                        EstLoss = _currentStrafeLoss,
                        IsOptimalAngle = isOptimalAngle,
                        IsOptimalPace = isOptimalPace,
                        IsOneKey = isOneKey,
                        IsTapPhase = isTapStrafe,
                        ReversalLagMs = _lastDeadAirTimer
                    });

                    if (_recentStrafes.Count > MaxStrafeHistory)
                    {
                        _recentStrafes.RemoveAt(_recentStrafes.Count - 1);
                    }

                    UserProfile.Instance.RecordStrafe(
                        _currentStrafeIsRight == true,
                        syncPct,
                        widthDeg,
                        isOneKey ? 0.0f : _lastOverlapTimer,
                        _lastDeadAirTimer,
                        badPct,
                        durMs,
                        _perfectStreak
                    );
                }

                // Reset for next strafe (including _currentStrafeHadMovementKey!)
                _currentStrafeIsRight = dirNow;
                _lastReversalBallX = _ballPos.X;
                _currentStrafeTimer = 0.0f;
                _currentStrafeAccumAngle = 0.0f;
                _currentStrafeSyncTicks = 0;
                _currentStrafeBadTicks = 0;
                _currentStrafeTotalTicks = 0;
                _currentStrafeGain = 0.0f;
                _currentStrafeLoss = 0.0f;
                _lastOverlapTimer = 0.0f;
                _lastDeadAirTimer = 0.0f;
                _currentStrafeHadMovementKey = isKeyEngaged;
            }

            // Accumulate active strafe
            _currentStrafeTimer += safeDt;
            _currentStrafeAccumAngle += MathF.Abs(deltaYaw);
            _currentStrafeTotalTicks++;
            if (isSync) _currentStrafeSyncTicks++;
            if (isBadAngle) _currentStrafeBadTicks++;

            // Zen Mode Auto-fade
            if (cfg.ZenModeAutoFade)
            {
                float targetAlpha = hasActiveInput ? 0.22f : 1.0f;
                float zenRate = 1.0f - MathF.Exp(-4.0f * safeDt);
                _zenFadeAlpha += (targetAlpha - _zenFadeAlpha) * zenRate;
            }
            else
            {
                _zenFadeAlpha = 1.0f;
            }

            // Intelligent Strafe Synchronization Coach Evaluation
            if (_lastCoachLang != cfg.Language)
            {
                _lastCoachLang = cfg.Language;
                _coachUpdateTimer = 5.0f;
                _coachAdviceCurrent = "";
            }
            _coachUpdateTimer += safeDt;
            if (_coachUpdateTimer >= 4.5f || string.IsNullOrEmpty(_coachAdviceCurrent))
            {
                _coachUpdateTimer = 0.0f;
                string newAdvice;
                Color newColor;

                if (isOneKey)
                {
                    if (_recentStrafes.Count < 3)
                    {
                        newAdvice = Loc.T(
                            $"One-Key calibration: hold [{inp.OneKeyAnchorKey}] continuously and tap [{inp.OneKeyTapKey}] on each reversal...",
                            $"Калибровка One-Key: зажмите [{inp.OneKeyAnchorKey}] и ритмично тапайте [{inp.OneKeyTapKey}] на разворотах мыши...");
                        newColor = Theme.HudMuted;
                    }
                    else
                    {
                        float sSync = GetRecentAverage(s => s.SyncPct, 6);
                        float sAngle = GetRecentAverage(s => s.AngleWidthDeg, 6);
                        float pressSync = OneKeyPressSyncPct;
                        float releaseSync = OneKeyReleaseSyncPct;
                        float tapDuty = OneKeyTapDutyPct;

                        if (_anchorLostAnim > 0.1f || !inp.OneKeyAnchorHeld)
                        {
                            newAdvice = Loc.T(
                                $"Anchor lost: keep [{inp.OneKeyAnchorKey}] held continuously while tapping [{inp.OneKeyTapKey}].",
                                $"Срыв базы: держите клавишу [{inp.OneKeyAnchorKey}] непрерывно зажатой, не отпуская при тапах.");
                            newColor = Theme.HudRed;
                        }
                        else if (releaseSync < pressSync - 12.0f && releaseSync < 72.0f)
                        {
                            newAdvice = Loc.T(
                                $"Late release (Release {releaseSync:F0}% vs Press {pressSync:F0}%): release [{inp.OneKeyTapKey}] earlier at the turn point.",
                                $"Задержка отпускания (Release {releaseSync:F0}% vs Press {pressSync:F0}%): отпускайте [{inp.OneKeyTapKey}] раньше на развороте.");
                            newColor = Theme.HudGold;
                        }
                        else if (pressSync < releaseSync - 12.0f && pressSync < 72.0f)
                        {
                            newAdvice = Loc.T(
                                $"Late press (Press {pressSync:F0}% vs Release {releaseSync:F0}%): tap [{inp.OneKeyTapKey}] right at mouse reversal.",
                                $"Задержка нажатия (Press {pressSync:F0}% vs Release {releaseSync:F0}%): жмите [{inp.OneKeyTapKey}] строго в точке разворота.");
                            newColor = Theme.HudGold;
                        }
                        else if (tapDuty < 38.0f)
                        {
                            newAdvice = Loc.T(
                                $"Short tap phase ({tapDuty:F0}%): hold [{inp.OneKeyTapKey}] slightly longer for 50/50 balance.",
                                $"Короткий тап ({tapDuty:F0}% фазы): удерживайте [{inp.OneKeyTapKey}] чуть дольше для баланса 50/50.");
                            newColor = Theme.HudGold;
                        }
                        else if (tapDuty > 62.0f)
                        {
                            newAdvice = Loc.T(
                                $"Long tap phase ({tapDuty:F0}%): release [{inp.OneKeyTapKey}] sooner for symmetric balance.",
                                $"Затянутый тап ({tapDuty:F0}% фазы): быстрее отпускайте [{inp.OneKeyTapKey}] для ровного баланса сторон.");
                            newColor = Theme.HudGold;
                        }
                        else if (sSync < 68.0f)
                        {
                            newAdvice = Loc.T(
                                $"Desync ({sSync:F0}%): mouse sweep does not match tap timing — align reversals with press/release.",
                                $"Рассинхрон ({sSync:F0}%): поворот мыши не совпадает с фазой тапа — синхронизируйте мах с нажатием и отжатием.");
                            newColor = Theme.HudRed;
                        }
                        else if (sAngle < 26.0f)
                        {
                            newAdvice = Loc.T(
                                $"Short sweep ({sAngle:F0}°): widen mouse arcs into the 30-35° target zone for stronger gain.",
                                $"Короткий мах ({sAngle:F0}°): ведите мышь шире в рамку 30-35° для лучшего набора скорости.");
                            newColor = Theme.HudGold;
                        }
                        else if (pressSync >= 78.0f && releaseSync >= 72.0f && MathF.Abs(tapDuty - 50.0f) <= 9.0f)
                        {
                            newAdvice = Loc.T(
                                $"Clean One-Key (Press {pressSync:F0}%, Release {releaseSync:F0}%, Balance {tapDuty:F0}%): crisp timing and symmetry.",
                                $"Чистый One-Key (Press {pressSync:F0}%, Release {releaseSync:F0}%, баланс {tapDuty:F0}%): точный отклик и симметрия 50/50.");
                            newColor = Theme.HudGreen;
                        }
                        else
                        {
                            newAdvice = Loc.T(
                                $"Steady One-Key pace ({sSync:F0}% sync, {tapDuty:F0}% balance): lock release timing onto the turn point.",
                                $"Хороший темп One-Key ({sSync:F0}% синхры, баланс {tapDuty:F0}%): точнее совмещайте отпускание с разворотом.");
                            newColor = Theme.HudText;
                        }
                    }
                }
                else
                {
                    if (_recentStrafes.Count < 3)
                    {
                        newAdvice = Loc.T(
                            "Perform 3-5 strafes (Space to start) to calibrate synchronization and timing analysis...",
                            "Выполните 3-5 стрейфов (Пробел для старта) для калибровки и анализа синхронизации...");
                        newColor = Theme.HudMuted;
                    }
                    else
                    {
                        float sSync = GetRecentAverage(s => s.SyncPct, 6);
                        float sOverlap = GetRecentAverage(s => s.OverlapMs, 6);
                        float sDeadAir = GetRecentAverage(s => s.DeadAirMs, 6);
                        float sAngle = GetRecentAverage(s => s.AngleWidthDeg, 6);
                        float sBadAng = GetRecentAverage(s => s.BadAnglesPct, 6);

                        if (sOverlap > 9.0f)
                        {
                            newAdvice = Loc.T(
                                $"Key overlap ({sOverlap:F0}ms): release [A] the exact instant you press [D] to avoid killing air speed.",
                                $"Перекрытие клавиш (Overlap {sOverlap:F0}мс): отпускайте [A] ровно в момент нажатия [D], чтобы не терять скорость.");
                            newColor = Theme.HudRed;
                        }
                        else if (sDeadAir > 18.0f)
                        {
                            newAdvice = Loc.T(
                                $"Late key switch (Dead Air {sDeadAir:F0}ms): mouse reverses before key press — switch A/D earlier.",
                                $"Задержка смены (Dead Air {sDeadAir:F0}мс): мышь уже пошла, а клавиша запаздывает — жмите раньше.");
                            newColor = Theme.HudGold;
                        }
                        else if (sSync < 68.0f)
                        {
                            newAdvice = Loc.T(
                                $"Desync ({sSync:F0}%): mouse direction mismatches A/D — flip mouse and key together.",
                                $"Рассинхрон ({sSync:F0}%): поворот мыши не совпадает с A/D — начинайте мах и клавишу одновременно.");
                            newColor = Theme.HudRed;
                        }
                        else if (sAngle < 26.0f)
                        {
                            newAdvice = Loc.T(
                                $"Narrow sweep ({sAngle:F0}°): extend mouse arcs into the 30-35° zone for optimal gain.",
                                $"Короткий мах ({sAngle:F0}°): ведите мышь шире в рамку 30-35° для оптимального набора скорости.");
                            newColor = Theme.HudGold;
                        }
                        else if (sAngle > 40.0f)
                        {
                            newAdvice = Loc.T(
                                $"Over-turning ({sAngle:F0}°): sweeping past 40° breaks air acceleration — tighten to 30-35°.",
                                $"Перекрут ({sAngle:F0}°): поворот шире 40° срывает ускорение — разворачивайте мышь в 30-35°.");
                            newColor = Theme.HudRed;
                        }
                        else if (sBadAng > 12.0f)
                        {
                            newAdvice = Loc.T(
                                $"Jerky motion ({sBadAng:F0}% bad angles): smooth out hand reversals without sudden wrist flicks.",
                                $"Резкие рывки ({sBadAng:F0}%): ведите мышь плавнее, без микро-дерганий кисти.");
                            newColor = Theme.HudGold;
                        }
                        else if (sSync >= 84.0f && sOverlap <= 4.0f)
                        {
                            newAdvice = Loc.T(
                                $"Clean sync ({sSync:F0}%): crisp key switches and steady 30-35° sweep. Maintain rhythm.",
                                $"Чистая синхронизация ({sSync:F0}%): ровные переключения и стабильный угол 30-35°. Держите ритм.");
                            newColor = Theme.HudGreen;
                        }
                        else
                        {
                            newAdvice = Loc.T(
                                $"Solid cadence ({sSync:F0}% sync): tighten reversal transitions to eliminate micro-pauses.",
                                $"Хороший темп ({sSync:F0}% синхры): делайте смену направления чище, без микропауз.");
                            newColor = Theme.HudText;
                        }
                    }
                }

                if (string.IsNullOrEmpty(_coachAdviceCurrent))
                {
                    _coachAdviceCurrent = newAdvice;
                    _coachAdviceColor = newColor;
                    _coachAdviceTarget = newAdvice;
                    _coachAdviceTargetColor = newColor;
                }
                else if (newAdvice != _coachAdviceTarget)
                {
                    _coachAdviceTarget = newAdvice;
                    _coachAdviceTargetColor = newColor;
                }
            }
        }

        private void SpawnReversalParticles(Vector2 pos, Color col)
        {
            for (int i = 0; i < 8; i++)
            {
                float angle = (float)(Random.Shared.NextDouble() * Math.PI * 2.0);
                float speed = (float)(Random.Shared.NextDouble() * 120.0 + 40.0);
                _particles.Add(new ReversalParticle
                {
                    Pos = pos,
                    Vel = new Vector2(MathF.Cos(angle) * speed, MathF.Sin(angle) * speed),
                    Life = 1.0f,
                    Col = col
                });
            }
        }

        private static Color WithZenAlpha(Color c, float zenAlpha)
        {
            return new Color(c.R, c.G, c.B, (byte)Math.Clamp((int)(c.A * zenAlpha), 0, 255));
        }

        public void Draw(int screenWidth, int screenHeight)
        {
            var cfg = AppConfig.Instance;
            float scale = Math.Clamp(cfg.UiScale, 0.85f, 1.25f);
            bool isOneKey = cfg.Technique == StrafeTechnique.OneKey;

            Theme.GetChromeMetrics(out _, out _, out int topChromeH, out int bottomBarH);
            int pad = 12;
            int areaX = pad;
            int areaY = topChromeH + pad;
            int areaW = Math.Max(400, screenWidth - pad * 2);
            int areaH = Math.Max(320, screenHeight - topChromeH - bottomBarH - pad * 2);

            int deckH = Math.Clamp((int)(134 * scale), 118, 168);
            int capH = Math.Clamp((int)(78 * scale), 68, 92);
            int balanceH = isOneKey ? 28 : 0;
            int alertH = 20;
            int gap = 10;

            int viewH = Math.Max(140, areaH - deckH - capH - balanceH - alertH - gap * 2);
            int viewX = areaX;
            int viewY = areaY;
            int viewW = areaW;

            // 1. Recessed Dark HUD Viewport (clipped cleanly so ball/trail never bleed onto VGUI chassis)
            Theme.DrawVguiScreen(viewX, viewY, viewW, viewH, withGrid: true);
            Theme.BeginClip(viewX + 2, viewY + 2, viewW - 4, viewH - 4);
            {
                string techTag = isOneKey
                    ? Loc.T($"STRAFE LAB  |  1-KEY SOCD (ANCHOR: {InputManager.Instance.OneKeyAnchorKey})", $"ЛАБ СТРЕЙФОВ  |  1-KEY SOCD (БАЗА: {InputManager.Instance.OneKeyAnchorKey})")
                    : Loc.T("STRAFE LAB  |  CLASSIC 2-KEY (A / D)", "ЛАБ СТРЕЙФОВ  |  КЛАССИКА 2-KEY (A / D)");
                Theme.DrawText(techTag, viewX + 12, viewY + 8, 10, Theme.HudMuted);

                string stTxt = IsTrainingRunning
                    ? Loc.T("LIVE — MOVE MOUSE & STRAFE", "АКТИВЕН — ВОДИТЕ МЫШЬ И СТРЕЙФЬТЕ")
                    : Loc.T("PAUSED — PRESS SPACE TO START", "ПАУЗА — НАЖМИТЕ ПРОБЕЛ ДЛЯ СТАРТА");
                int stW = Theme.MeasureText(stTxt, 10);
                Theme.DrawText(stTxt, viewX + viewW - 12 - stW, viewY + 8, 10, IsTrainingRunning ? Theme.HudGreen : Theme.HudGold);

                int vcx = viewX + viewW / 2;
                int vcy = viewY + viewH / 2 + 6;
                Color axisCol = Theme.IsFlatOled ? new Color((byte)44, (byte)44, (byte)44, (byte)140) : new Color((byte)95, (byte)112, (byte)86, (byte)65);
                Raylib.DrawLine(viewX + 16, vcy, viewX + viewW - 16, vcy, axisCol);
                Raylib.DrawLine(vcx, viewY + 26, vcx, viewY + viewH - 12, axisCol);

                DrawAngleTargetGuides(viewX, viewY, viewW, viewH, scale);
                DrawEdgeGlowVignettes(viewX, viewY, viewW, viewH);
                DrawSmoothnessTrail(viewY + 24, viewY + viewH - 12, vcy);
                DrawReversalParticles();
                DrawFollowerBall(viewY + 24, viewY + viewH - 12, vcy);
            }
            Theme.EndClip();

            // 2. Reversal Diagnostic Alert Strip
            int alertY = viewY + viewH + 2;
            DrawReversalAlert(screenWidth, alertY);

            // 3. Sunken 6-Column Telemetry Strip
            int capY = alertY + alertH;
            DrawTelemetryStrip(areaX, capY, areaW, capH, scale);

            int nextY = capY + capH + gap;
            if (isOneKey)
            {
                DrawOneKeyBalanceBar(areaX, nextY - 4, areaW, 24);
                nextY += balanceH;
            }

            // 4. Bottom 3-Column VGUI2 Deck
            int deckY = areaY + areaH - deckH;
            if (deckY < nextY) deckY = nextY;
            int actualDeckH = Math.Max(92, areaY + areaH - deckY);

            int showkeysW = Math.Clamp((int)(190 * scale), 166, 224);
            int leftDeckW = Math.Clamp((int)(290 * scale), 240, Math.Max(240, (areaW - showkeysW - gap * 2) / 2));
            int centerDeckX = areaX + leftDeckW + gap;
            int rightDeckX = centerDeckX + showkeysW + gap;
            int rightDeckW = Math.Max(180, areaX + areaW - rightDeckX);

            DrawLeftControlBox(areaX, deckY, leftDeckW, actualDeckH, scale);
            DrawShowkeysBox(centerDeckX, deckY, showkeysW, actualDeckH, scale);
            DrawLiveCoachPanel(rightDeckX, deckY, rightDeckW, actualDeckH, scale);

            // 5. Tooltip on top of all layers
            if (_pendingTooltip.HasValue && !Theme.InputBlocked)
            {
                Theme.DrawTooltip(_pendingTooltip.Value.x, _pendingTooltip.Value.y, _pendingTooltip.Value.title, _pendingTooltip.Value.desc, _pendingTooltip.Value.bench);
            }
            _pendingTooltip = null;
        }

        private void DrawLeftControlBox(int x, int y, int w, int h, float scale)
        {
            var cfg = AppConfig.Instance;
            Theme.DrawVguiGroupBox(x, y, w, h, Loc.T("Session & Technique", "Техника и управление"));

            int ix = x + 10;
            int iw = w - 20;
            int iy = y + 20;
            int btnH = Math.Clamp((h - 46) / 3, 22, 28);

            string[] techLabels = { Loc.T("Classic A/D", "Классика A/D"), "1-Key SOCD" };
            int curTech = cfg.Technique == StrafeTechnique.OneKey ? 1 : 0;
            int nextTech = Theme.DrawSegmentedControl(ix, iy, iw, btnH, techLabels, curTech, 10);
            if (nextTech != curTech)
            {
                cfg.Technique = nextTech == 1 ? StrafeTechnique.OneKey : StrafeTechnique.Classic;
                AppConfig.Save();
            }
            iy += btnH + 6;

            int halfW = (iw - 6) / 2;
            string runLbl = IsTrainingRunning ? Loc.T("Pause [Space]", "Пауза [Space]") : Loc.T("Start [Space]", "Старт [Space]");
            if (Theme.DrawButton(ix, iy, halfW, btnH, runLbl, IsTrainingRunning, 10))
            {
                IsTrainingRunning = !IsTrainingRunning;
                InputManager.Instance.SetCursorLock(IsTrainingRunning);
            }
            if (Theme.DrawButton(ix + halfW + 6, iy, iw - halfW - 6, btnH, Loc.T("Reset [R]", "Сброс [R]"), false, 10))
            {
                Reset();
            }
            iy += btnH + 6;

            string histLbl = Loc.T($"Strafe History ({_recentStrafes.Count})", $"История стрейфов ({_recentStrafes.Count})");
            if (Theme.DrawButton(ix, iy, iw, btnH, histLbl, ShowHistoryModal, 10))
            {
                ShowHistoryModal = !ShowHistoryModal;
            }
        }

        private void DrawShowkeysBox(int x, int y, int w, int h, float scale)
        {
            var inp = InputManager.Instance;
            var cfg = AppConfig.Instance;
            bool isOneKey = cfg.Technique == StrafeTechnique.OneKey;

            Theme.DrawVguiGroupBox(x, y, w, h, Loc.T("Showkeys", "Клавиши"));

            int pad = 10;
            int gap = 4;
            int innerY = y + 18;
            int innerH = Math.Max(68, h - 26);
            int keyW = Math.Clamp((w - pad * 2 - gap * 2) / 3, 32, 48);
            int keyH = Math.Clamp((innerH - gap * 2 - 20) / 2, 22, 32);
            int auxH = Math.Clamp(innerH - keyH * 2 - gap * 2, 18, 24);
            int totalW = keyW * 3 + gap * 2;
            int startX = x + (w - totalW) / 2;

            int row1Y = innerY;
            int row2Y = row1Y + keyH + gap;
            int row3Y = row2Y + keyH + gap;

            DrawVguiShowKey(startX + keyW + gap, row1Y, keyW, keyH, "W", inp.KeyW, false, 11);

            string aSub = isOneKey && inp.KeyA && inp.KeyD && inp.EffectiveKeyA ? "L" : "";
            string dSub = isOneKey && inp.KeyA && inp.KeyD && inp.EffectiveKeyD ? "L" : "";
            DrawVguiShowKey(startX, row2Y, keyW, keyH, "A", inp.KeyA, true, 11, aSub);
            DrawVguiShowKey(startX + keyW + gap, row2Y, keyW, keyH, "S", inp.KeyS, false, 11);
            DrawVguiShowKey(startX + (keyW + gap) * 2, row2Y, keyW, keyH, "D", inp.KeyD, true, 11, dSub);

            int auxW = (totalW - gap) / 2;
            DrawVguiShowKey(startX, row3Y, auxW, auxH, "DUCK", inp.KeyDuck, false, 8);
            DrawVguiShowKey(startX + auxW + gap, row3Y, totalW - auxW - gap, auxH, "JUMP", inp.KeyJump, false, 8);
        }

        private static void DrawVguiShowKey(int x, int y, int w, int h, string label, bool pressed, bool isStrafeKey, int fontSize, string sub = "")
        {
            if (pressed)
                Theme.DrawVguiInset(x, y, w, h, Theme.BgButtonActive);
            else
                Theme.DrawVguiOutset(x, y, w, h, Theme.BgDark);

            Color col = pressed
                ? (isStrafeKey ? Theme.NeonCyan : Theme.TextWhite)
                : (isStrafeKey ? Theme.TextWhite : Theme.TextMuted);
            string disp = string.IsNullOrEmpty(sub) ? label : $"{label}*";
            int tw = Theme.MeasureText(disp, fontSize);
            int th = Theme.GetScaledFontSize(fontSize);
            int shift = pressed ? 1 : 0;
            Theme.DrawText(disp, x + (w - tw) / 2 + shift, y + (h - th) / 2 + shift, fontSize, col);
        }

        private void DrawLiveCoachPanel(int x, int y, int w, int h, float scale)
        {
            Theme.DrawVguiGroupBox(x, y, w, h, Loc.T("Advisor Console", "Консоль советника"));

            int bx = x + 10;
            int by = y + 18;
            int bw = Math.Max(40, w - 20);
            int bh = Math.Max(40, h - 26);

            Theme.DrawVguiInset(bx, by, bw, bh, Theme.BgHudScreen);

            string advice = string.IsNullOrEmpty(_coachAdviceCurrent)
                ? Loc.T("Perform 3-5 strafes (Space to start) to calibrate synchronization and timing analysis...", "Выполните 3-5 стрейфов (Пробел для старта) для калибровки и анализа синхронизации...")
                : _coachAdviceCurrent;

            Theme.BeginClip(bx + 6, by + 4, bw - 12, bh - 8);
            Theme.DrawText("] kz_advisor", bx + 8, by + 6, 9, Theme.HudMuted);
            Theme.DrawWrappedText(advice, bx + 8, by + 22, bw - 16, 10, 4, _coachAdviceColor);
            Theme.EndClip();
        }

        private void DrawSmoothnessTrail(int minY, int maxY, int centerY)
        {
            if (_trail.Count < 2) return;

            for (int i = 0; i < _trail.Count - 1; i++)
            {
                var p0 = _trail[i];
                var p1 = _trail[i + 1];

                float progress = (float)i / _trail.Count;
                float thickness = Math.Max(1.0f, 3.2f * (1.0f - progress));
                byte alpha = (byte)Math.Clamp(235 * (1.0f - progress * 0.85f), 30, 245);

                Vector2 v0 = new(p0.Pos.X, Math.Clamp(centerY + (p0.Pos.Y - Raylib.GetScreenHeight() * 0.34f), minY, maxY));
                Vector2 v1 = new(p1.Pos.X, Math.Clamp(centerY + (p1.Pos.Y - Raylib.GetScreenHeight() * 0.34f), minY, maxY));

                Color col = new(p0.Col.R, p0.Col.G, p0.Col.B, alpha);
                Raylib.DrawLineEx(v0, v1, thickness, col);
            }
        }

        private void DrawReversalParticles()
        {
            foreach (var p in _particles)
            {
                byte alpha = (byte)Math.Clamp(255 * p.Life, 0, 255);
                Raylib.DrawRectangle((int)p.Pos.X, (int)p.Pos.Y, 2, 2, new Color(p.Col.R, p.Col.G, p.Col.B, alpha));
            }
        }

        private void DrawFollowerBall(int minY, int maxY, int centerY)
        {
            var inp = InputManager.Instance;
            var cfg = AppConfig.Instance;
            bool hasMotion = MathF.Abs(inp.DeltaYawDegrees) > 0.01f;
            Color ballCol = hasMotion ? (_trail.Count > 0 ? _trail[0].Col : Theme.HudGreen) : Theme.HudMuted;

            int bx = (int)_ballPos.X;
            int by = (int)Math.Clamp(centerY + (_ballPos.Y - Raylib.GetScreenHeight() * 0.34f), minY, maxY);

            if (_metroPulseAnim > 0.05f)
            {
                int pSize = (int)(16 + _metroPulseAnim * 14.0f);
                Raylib.DrawRectangleLines(bx - pSize / 2, by - pSize / 2, pSize, pSize, new Color(ballCol.R, ballCol.G, ballCol.B, (byte)(160 * _metroPulseAnim)));
            }

            int rSize = 10;
            Raylib.DrawRectangleLines(bx - rSize, by - rSize, rSize * 2, rSize * 2, new Color(ballCol.R, ballCol.G, ballCol.B, (byte)185));
            Raylib.DrawLine(bx - rSize - 4, by, bx + rSize + 4, by, ballCol);
            Raylib.DrawLine(bx, by - rSize - 4, bx, by + rSize + 4, ballCol);
            Raylib.DrawRectangle(bx - 1, by - 1, 3, 3, Theme.HudText);

            string keyText;
            Color kCol;
            if (cfg.Technique == StrafeTechnique.OneKey)
            {
                if (inp.EffectiveKeyA && inp.EffectiveKeyD) { keyText = "[A+D]"; kCol = Theme.HudGold; }
                else if (inp.EffectiveKeyA) { keyText = inp.KeyD ? "[A SOCD]" : "[A]"; kCol = Theme.HudGreen; }
                else if (inp.EffectiveKeyD) { keyText = inp.KeyA ? "[D SOCD]" : "[D]"; kCol = Theme.HudGreen; }
                else { keyText = ""; kCol = Theme.HudMuted; }
            }
            else
            {
                keyText = inp.KeyA ? "[A]" : (inp.KeyD ? "[D]" : "");
                kCol = inp.KeyA ? Theme.HudGreen : Theme.HudGold;
            }

            if (!string.IsNullOrEmpty(keyText))
            {
                Theme.DrawText(keyText, bx + 16, by - 7, 11, kCol);
            }
        }

        private void DrawAngleTargetGuides(int viewX, int viewY, int viewW, int viewH, float scale)
        {
            float fovDegrees = 90.0f;
            float pxPerDeg = (viewW * 0.92f) / fovDegrees;

            float curAngle = _currentStrafeAccumAngle;
            bool isOptimal = curAngle >= 27.0f && curAngle <= 38.0f;
            bool isOver = curAngle > 39.0f;

            if (_lastReversalBallX > 10.0f && _currentStrafeIsRight != null)
            {
                float dirSign = _currentStrafeIsRight == true ? 1.0f : -1.0f;
                float dyn30 = _lastReversalBallX + dirSign * 30.0f * pxPerDeg;
                float dyn35 = _lastReversalBallX + dirSign * 35.0f * pxPerDeg;
                float minX = MathF.Min(dyn30, dyn35);
                float maxX = MathF.Max(dyn30, dyn35);
                int boxW = (int)MathF.Max(16.0f, maxX - minX);

                int boxY = viewY + 34;
                int boxH = Math.Max(40, viewH - 52);

                Color dynCol = isOptimal ? Theme.HudGreen : (isOver ? Theme.HudRed : Theme.HudGold);

                Raylib.DrawRectangle((int)minX, boxY, boxW, boxH, new Color(dynCol.R, dynCol.G, dynCol.B, (byte)28));
                Raylib.DrawRectangleLines((int)minX, boxY, boxW, boxH, dynCol);

                string dynLabel = _currentStrafeIsRight == true ? "30-35° >>" : "<< 30-35°";
                int dlw = Theme.MeasureText(dynLabel, 10);
                int labelX = Math.Clamp((int)(minX + boxW / 2 - dlw / 2), viewX + 8, Math.Max(viewX + 8, viewX + viewW - dlw - 8));
                Theme.DrawText(dynLabel, labelX, boxY - 14, 10, dynCol);
            }
        }

        private void DrawEdgeGlowVignettes(int viewX, int viewY, int viewW, int viewH)
        {
            if (_leftEdgeGlowAlpha > 0.05f)
            {
                byte a = (byte)Math.Clamp(190 * _leftEdgeGlowAlpha, 0, 220);
                Raylib.DrawRectangle(viewX + 2, viewY + 2, 4, viewH - 4, new Color(_leftEdgeGlowColor.R, _leftEdgeGlowColor.G, _leftEdgeGlowColor.B, a));
            }
            if (_rightEdgeGlowAlpha > 0.05f)
            {
                byte a = (byte)Math.Clamp(190 * _rightEdgeGlowAlpha, 0, 220);
                Raylib.DrawRectangle(viewX + viewW - 6, viewY + 2, 4, viewH - 4, new Color(_rightEdgeGlowColor.R, _rightEdgeGlowColor.G, _rightEdgeGlowColor.B, a));
            }
        }

        private void DrawTelemetryStrip(int x, int y, int w, int h, float scale)
        {
            var cfg = AppConfig.Instance;
            var inp = InputManager.Instance;
            bool isOneKey = cfg.Technique == StrafeTechnique.OneKey;

            Theme.DrawVguiInset(x, y, w, h, Theme.BgDeepWell);

            int colCount = 6;
            int colW = w / colCount;

            float overallAvgAngle = _recentStrafes.Count > 0 ? GetRecentAverage(s => s.AngleWidthDeg) : _currentStrafeAccumAngle;
            float overallBadAng   = _recentStrafes.Count > 0 ? GetRecentAverage(s => s.BadAnglesPct)  : 0.0f;
            float avgGain         = _recentStrafes.Count > 0 ? GetRecentAverage(s => s.EstGain)       : _currentStrafeGain;
            float avgLoss         = _recentStrafes.Count > 0 ? GetRecentAverage(s => s.EstLoss)       : _currentStrafeLoss;

            Vector2 mouse = Raylib.GetMousePosition();
            bool canTooltip = !InputManager.Instance.CursorLocked && !Theme.InputBlocked && cfg.ShowTooltips;

            if (isOneKey)
            {
                float pressSync = OneKeyPressSyncPct;
                Color pressCol = pressSync >= 80 ? Theme.NeonGreen : (pressSync >= 68 ? Theme.NeonGold : Theme.NeonOrange);
                DrawTelemetryCol(0, x, y, colW, h, Loc.T("PRESS SYNC", "СИНХРА НАЖАТИЯ"), $"{pressSync:F1}%", $"TAP [{inp.OneKeyTapKey}]", pressCol);
                if (canTooltip && mouse.X >= x && mouse.X < x + colW && mouse.Y >= y && mouse.Y <= y + h)
                    _pendingTooltip = ((int)mouse.X, (int)mouse.Y, Loc.T("ONE-KEY PRESS SYNC", "СИНХРОНИЗАЦИЯ НАЖАТИЯ"),
                        Loc.T("Accuracy of pressing the tap key when reversing mouse into tap direction.", "Точность нажатия тап-клавиши в момент разворота мыши."), "> 80%");

                float releaseSync = OneKeyReleaseSyncPct;
                Color relCol = releaseSync >= 78 ? Theme.NeonGreen : (releaseSync >= 65 ? Theme.NeonGold : Theme.NeonOrange);
                DrawTelemetryCol(1, x + colW, y, colW, h, Loc.T("RELEASE SYNC", "СИНХРА ОТЖАТИЯ"), $"{releaseSync:F1}%", Loc.T("RELEASE TO BASE", "ВОЗВРАТ В БАЗУ"), relCol);
                if (canTooltip && mouse.X >= x + colW && mouse.X < x + colW * 2 && mouse.Y >= y && mouse.Y <= y + h)
                    _pendingTooltip = ((int)mouse.X, (int)mouse.Y, Loc.T("ONE-KEY RELEASE SYNC", "СИНХРОНИЗАЦИЯ ОТЖАТИЯ"),
                        Loc.T("Accuracy of releasing the tap key when reversing back to anchor direction.", "Точность отпускания тапа при возврате в базовую сторону."), "> 78%");

                float anchorDuty = OneKeyAnchorDutyPct;
                float tapDuty = OneKeyTapDutyPct;
                Color dutyCol = MathF.Abs(tapDuty - 50.0f) <= 7.0f ? Theme.NeonGreen : Theme.NeonGold;
                DrawTelemetryCol(2, x + colW * 2, y, colW, h, Loc.T("PHASE BALANCE", "БАЛАНС ФАЗ"), $"{anchorDuty:F0}/{tapDuty:F0}%", Loc.T("TARGET 50/50", "ЦЕЛЬ 50/50"), dutyCol);
                if (canTooltip && mouse.X >= x + colW * 2 && mouse.X < x + colW * 3 && mouse.Y >= y && mouse.Y <= y + h)
                    _pendingTooltip = ((int)mouse.X, (int)mouse.Y, Loc.T("PHASE BALANCE", "БАЛАНС СТОРОН"),
                        Loc.T("Time split between anchor key and tap key. 50/50 gives a straight path.", "Соотношение времени базы и тапа. 50/50 дает ровную траекторию."), "48-52%");
            }
            else
            {
                Color syncCol = _smoothedAvgSync >= 80 ? Theme.NeonGreen : (_smoothedAvgSync >= 65 ? Theme.NeonGold : Theme.NeonOrange);
                DrawTelemetryCol(0, x, y, colW, h, Loc.T("AVG SYNC", "СРЕДНЯЯ СИНХРА"), $"{_smoothedAvgSync:F1}%", $"LIVE {_liveRollingSyncPct:F0}%", syncCol);
                if (canTooltip && mouse.X >= x && mouse.X < x + colW && mouse.Y >= y && mouse.Y <= y + h)
                    _pendingTooltip = ((int)mouse.X, (int)mouse.Y, Loc.T("AVERAGE SYNCHRONIZATION", "СРЕДНЯЯ СИНХРОНИЗАЦИЯ"),
                        Loc.T("Percentage of ticks where mouse turn direction matches held A/D key.", "Доля тиков, когда поворот мыши совпадает с зажатой клавишей A/D."), "> 85%");

                Color angCol = (overallAvgAngle >= 26 && overallAvgAngle <= 40) ? Theme.NeonGreen : Theme.NeonCyan;
                DrawTelemetryCol(1, x + colW, y, colW, h, Loc.T("AVG ANGLE", "СРЕДНИЙ УГОЛ"), $"{overallAvgAngle:F1}°", Loc.T("TARGET 30-35°", "ЦЕЛЬ 30-35°"), angCol);
                if (canTooltip && mouse.X >= x + colW && mouse.X < x + colW * 2 && mouse.Y >= y && mouse.Y <= y + h)
                    _pendingTooltip = ((int)mouse.X, (int)mouse.Y, Loc.T("STRAFE SWEEP ANGLE", "УГОЛ ПОВОРОТА СТРЕЙФА"),
                        Loc.T("Average mouse turn width per strafe in degrees.", "Средняя ширина разворота мыши за один стрейф в градусах."), "30-35°");

                Color badCol = overallBadAng <= 5.0f ? Theme.NeonGreen : (overallBadAng <= 15.0f ? Theme.NeonGold : Theme.NeonRed);
                DrawTelemetryCol(2, x + colW * 2, y, colW, h, Loc.T("BAD ANGLES", "ПЛОХИЕ УГЛЫ"), $"{overallBadAng:F1}%", Loc.T("JERKS / LOSS", "РЫВКИ / ПОТЕРИ"), badCol);
                if (canTooltip && mouse.X >= x + colW * 2 && mouse.X < x + colW * 3 && mouse.Y >= y && mouse.Y <= y + h)
                    _pendingTooltip = ((int)mouse.X, (int)mouse.Y, Loc.T("BAD ANGLES", "ПЛОХИЕ УГЛЫ"),
                        Loc.T("Share of ticks with sudden jerks, counter-strafe, or overlap.", "Процент тиков с резкими рывками, контр-стрейфом или перекрытием."), "< 3.0%");
            }

            DrawTelemetryCol(3, x + colW * 3, y, colW, h, Loc.T("GAIN / LOSS", "НАБОР / ПОТЕРЯ"), $"+{avgGain:F1}/-{avgLoss:F2}", "U/S", Theme.NeonBlue);
            if (canTooltip && mouse.X >= x + colW * 3 && mouse.X < x + colW * 4 && mouse.Y >= y && mouse.Y <= y + h)
                _pendingTooltip = ((int)mouse.X, (int)mouse.Y, Loc.T("SPEED GAIN & LOSS", "НАБОР И ПОТЕРЯ СКОРОСТИ"),
                    Loc.T("Estimated air speed gained vs lost per strafe (units/sec).", "Расчетный прирост и потеря скорости за один стрейф (u/s)."), "+10..+16 u/s");

            if (cfg.MetronomeEnabled)
            {
                DrawTelemetryCol(4, x + colW * 4, y, colW, h, Loc.T("METRONOME", "МЕТРОНОМ"), $"{cfg.TargetStrafeDurationMs:F0}ms", $"{cfg.CalculatedMetronomeBpm} BPM", Theme.NeonGold);
            }
            else
            {
                float curDur = _recentStrafes.Count > 0
                    ? GetRecentAverage(s => s.DurationMs, 3)
                    : (_freestyleAvgStrafeDurationMs > 20.0f ? _freestyleAvgStrafeDurationMs : 95.0f);
                float estStrafes = AppConfig.EstimateStrafesInJump(curDur);
                int liveBpm = (int)(60000.0f / Math.Max(20.0f, curDur));
                DrawTelemetryCol(4, x + colW * 4, y, colW, h, Loc.T("CS2 EQUIV", "ЭКВИВАЛЕНТ CS2"), $"~{estStrafes:F1}", $"{curDur:F0}ms / {liveBpm}BPM", Theme.NeonGold);
            }

            string streakStr = _perfectStreak > 1
                ? Loc.T($"STREAK {_perfectStreak} (BEST {_bestStreak})", $"СЕРИЯ {_perfectStreak} (ЛУЧШ {_bestStreak})")
                : Loc.T("COMPLETED", "ВЫПОЛНЕНО");
            Color streakCol = _perfectStreak >= 5 ? Theme.NeonGold : Theme.TextWhite;
            DrawTelemetryCol(5, x + colW * 5, y, w - colW * 5, h, Loc.T("STRAFES", "СТРЕЙФОВ"), $"#{_totalStrafesCompleted}", streakStr, streakCol);
        }

        private static void DrawTelemetryCol(int colIndex, int x, int y, int w, int h, string label, string mainVal, string subVal, Color valColor)
        {
            if (colIndex > 0)
                Raylib.DrawLine(x, y + 6, x, y + h - 6, Theme.Border);

            int cx = x + w / 2;
            int maxInnerW = Math.Max(20, w - 10);

            string truncLabel = Theme.TruncateText(label, maxInnerW, 9);
            int lw = Theme.MeasureText(truncLabel, 9);
            Theme.DrawText(truncLabel, cx - lw / 2, y + 6, 9, Theme.TextMuted);

            int mainFont = 19;
            int mw = Theme.MeasureDisplayText(mainVal, mainFont);
            if (mw > maxInnerW) { mainFont = 16; mw = Theme.MeasureDisplayText(mainVal, mainFont); }
            if (mw > maxInnerW) { mainFont = 13; mw = Theme.MeasureDisplayText(mainVal, mainFont); }
            int mainY = y + (h - Theme.GetScaledFontSize(mainFont)) / 2 + 1;
            Theme.DrawDisplayText(mainVal, cx - mw / 2, mainY, mainFont, valColor);

            string truncSub = Theme.TruncateText(subVal, maxInnerW, 8);
            int sw = Theme.MeasureText(truncSub, 8);
            Theme.DrawText(truncSub, cx - sw / 2, y + h - Theme.GetScaledFontSize(8) - 5, 8, Theme.TextDim);
        }

        private void DrawOneKeyBalanceBar(int x, int y, int w, int h)
        {
            var inp = InputManager.Instance;
            Theme.DrawVguiInset(x, y, w, h, Theme.BgDeepWell);

            float anchorPct = OneKeyAnchorDutyPct;
            float tapPct = OneKeyTapDutyPct;
            int midX = x + w / 2;
            Raylib.DrawLine(midX, y + 2, midX, y + h - 2, Theme.NeonGold);

            float dev = tapPct - 50.0f;
            int fillW = (int)((MathF.Abs(dev) / 50.0f) * Math.Max(10, w / 2 - 40));
            Color fillCol = MathF.Abs(dev) <= 6.0f ? Theme.NeonGreen : (MathF.Abs(dev) <= 14.0f ? Theme.NeonGold : Theme.NeonRed);

            if (dev > 0)
                Raylib.DrawRectangle(midX, y + 3, fillW, h - 6, new Color(fillCol.R, fillCol.G, fillCol.B, (byte)110));
            else if (dev < 0)
                Raylib.DrawRectangle(midX - fillW, y + 3, fillW, h - 6, new Color(fillCol.R, fillCol.G, fillCol.B, (byte)110));

            int textY = y + (h - Theme.GetScaledFontSize(9)) / 2;
            Theme.DrawText($"{inp.OneKeyAnchorKey}: {anchorPct:F0}%", x + 10, textY, 9, Theme.NeonCyan);
            string rightLabel = $"{inp.OneKeyTapKey}: {tapPct:F0}%";
            Theme.DrawText(rightLabel, x + w - Theme.MeasureText(rightLabel, 9) - 10, textY, 9, Theme.NeonOrange);

            string statusText = MathF.Abs(dev) <= 6.0f
                ? Loc.T("50/50 BALANCED", "БАЛАНС 50/50")
                : (dev > 0 ? Loc.T($"TAP +{dev:F0}%", $"ТАП +{dev:F0}%") : Loc.T($"BASE {-dev:F0}%", $"БАЗА {-dev:F0}%"));
            Theme.DrawText(statusText, midX - Theme.MeasureText(statusText, 9) / 2, textY, 9, fillCol);
        }

        private void DrawReversalAlert(int screenWidth, int topY)
        {
            if (_reversalFeedbackAnim <= 0.01f || string.IsNullOrEmpty(_reversalFeedbackText)) return;

            int cx = screenWidth / 2;
            int rtw = Theme.MeasureText(_reversalFeedbackText, 10);
            byte alpha = (byte)Math.Clamp(255 * _reversalFeedbackAnim, 0, 255);
            Color alertCol = new(_reversalFeedbackCol.R, _reversalFeedbackCol.G, _reversalFeedbackCol.B, alpha);
            Theme.DrawText(_reversalFeedbackText, cx - rtw / 2, topY + 2, 10, alertCol);
        }

        public void DrawHistoryModal(int screenWidth, int screenHeight)
        {
            float scale = Math.Clamp(AppConfig.Instance.UiScale, 0.85f, 1.25f);
            int modalW = Math.Min((int)(1080 * scale), screenWidth - 36);
            int modalH = Math.Min((int)(560 * scale), screenHeight - 64);
            int modalX = (screenWidth - modalW) / 2;
            int modalY = (screenHeight - modalH) / 2;

            Raylib.DrawRectangle(0, 0, screenWidth, screenHeight, new Color((byte)0, (byte)0, (byte)0, (byte)160));
            Theme.DrawBackdropBlur(modalX, modalY, modalW, modalH, 4);

            Vector2 mouse = Raylib.GetMousePosition();
            if (Raylib.IsMouseButtonPressed(MouseButton.Left))
            {
                if (mouse.X < modalX || mouse.X > modalX + modalW || mouse.Y < modalY || mouse.Y > modalY + modalH)
                {
                    ShowHistoryModal = false;
                    return;
                }
            }

            Theme.DrawVguiOutset(modalX, modalY, modalW, modalH, Theme.BgDark);
            int headH = (int)(32 * scale);
            Raylib.DrawRectangle(modalX + 1, modalY + 1, modalW - 2, headH, Theme.BgPanelHeader);
            Raylib.DrawLine(modalX + 1, modalY + headH, modalX + modalW - 2, modalY + headH, Theme.BevelDark);

            string title = Loc.T($"Strafe Telemetry History ({_totalStrafesCompleted} total)", $"История стрейфов (всего: {_totalStrafesCompleted})");
            Theme.DrawText(title, modalX + 12, modalY + (headH - Theme.GetScaledFontSize(11)) / 2, 11, Theme.NeonCyan);

            int closeW = (int)(76 * scale);
            int closeH = (int)(22 * scale);
            if (Theme.DrawButton(modalX + modalW - closeW - 8, modalY + (headH - closeH) / 2, closeW, closeH, Loc.T("Close", "Закрыть"), false, 10))
            {
                ShowHistoryModal = false;
                return;
            }

            int tableX = modalX + 12;
            int tableY = modalY + headH + 10;
            int tableW = modalW - 24;
            int rowH = (int)(22 * scale);

            string[] heads = Loc.IsRu
                ? new[] { "#", "КЛАВ.", "ДЛИТ.", "ЦЕЛЬ", "СДВИГ", "УГОЛ", "СИНХРА", "OVER", "DEAD", "GAIN", "LOSS", "ОЦЕНКА" }
                : new[] { "#", "KEY", "DUR", "TARGET", "OFFSET", "SWEEP", "SYNC", "OVER", "DEAD", "GAIN", "LOSS", "RATING" };
            float[] pcts = { 0.045f, 0.085f, 0.080f, 0.080f, 0.085f, 0.085f, 0.075f, 0.075f, 0.075f, 0.070f, 0.070f, 0.175f };
            int[] colX = new int[heads.Length];
            int[] colW = new int[heads.Length];
            int cxAccum = tableX;
            for (int c = 0; c < heads.Length; c++)
            {
                colX[c] = cxAccum;
                colW[c] = (c == heads.Length - 1) ? (tableX + tableW - cxAccum) : (int)(tableW * pcts[c]);
                cxAccum += colW[c];
            }

            int headTextY = tableY + (rowH - Theme.GetScaledFontSize(9)) / 2;
            for (int h = 0; h < heads.Length; h++)
            {
                Theme.DrawVguiOutset(colX[h], tableY, colW[h], rowH, Theme.BgDark);
                Theme.DrawText(Theme.TruncateText(heads[h], colW[h] - 8, 9), colX[h] + 5, headTextY, 9, Theme.TextWhite);
            }

            int listY = tableY + rowH + 1;
            int listH = Math.Max(40, modalY + modalH - listY - 12);
            Theme.DrawVguiInset(tableX, listY, tableW, listH, Theme.BgDeepWell);

            int stepH = rowH;
            float totalContentH = _recentStrafes.Count * stepH;
            float maxScroll = MathF.Max(0f, totalContentH - (listH - 4));

            float wheel = Raylib.GetMouseWheelMove();
            if (MathF.Abs(wheel) > 0.01f && mouse.X >= tableX && mouse.X <= tableX + tableW && mouse.Y >= listY && mouse.Y <= listY + listH)
            {
                _historyScrollY = Math.Clamp(_historyScrollY - wheel * 36.0f, 0f, maxScroll);
            }
            _historyScrollY = Math.Clamp(_historyScrollY, 0f, maxScroll);

            Theme.BeginClip(tableX + 2, listY + 2, tableW - 4, listH - 4);

            if (_recentStrafes.Count == 0)
            {
                string emptyMsg = Loc.T("Press Space and perform A/D strafes to log telemetry...", "Нажмите Пробел и выполните стрейфы A/D для записи истории...");
                Theme.DrawText(emptyMsg, tableX + 12, listY + 14, 10, Theme.TextDim);
            }
            else
            {
                for (int i = 0; i < _recentStrafes.Count; i++)
                {
                    int ry = listY + 2 + i * stepH - (int)_historyScrollY;
                    if (ry + rowH < listY || ry > listY + listH) continue;

                    var s = _recentStrafes[i];
                    if (i % 2 == 1)
                        Raylib.DrawRectangle(tableX + 2, ry, tableW - 4, rowH, Theme.BgRecessed);

                    int ty = ry + (rowH - Theme.GetScaledFontSize(9)) / 2;
                    string keyLabel = s.IsOneKey ? (s.IsTapPhase ? $"{s.Key} [T]" : $"{s.Key} [B]") : s.Key;
                    float paceErr = s.DurationMs - s.TargetDurationMs;
                    Color paceCol = MathF.Abs(paceErr) <= 25.0f ? Theme.NeonGreen : (paceErr > 0 ? Theme.NeonRed : Theme.NeonGold);
                    Color angCol = s.IsOptimalAngle ? Theme.NeonGreen : (s.AngleWidthDeg < 26 ? Theme.NeonCyan : Theme.NeonOrange);
                    Color syncCol = s.SyncPct >= 80.0f ? Theme.NeonGreen : (s.SyncPct >= 65.0f ? Theme.NeonGold : Theme.NeonRed);
                    Color overCol = (s.IsOneKey || s.OverlapMs <= 5.0f) ? Theme.NeonGreen : Theme.NeonRed;
                    Color deadCol = s.DeadAirMs <= 15.0f ? Theme.NeonGreen : Theme.NeonGold;

                    string rating;
                    bool isPerf = false, isGood = false;
                    if (s.IsOneKey)
                    {
                        isPerf = s.IsOptimalPace && s.IsOptimalAngle && s.SyncPct >= 75.0f && s.ReversalLagMs <= 16.0f;
                        isGood = !isPerf && s.SyncPct >= 70.0f;
                        rating = isPerf ? Loc.T("PERFECT 1K", "ИДЕАЛ 1K") : (isGood ? Loc.T("GOOD 1K", "ХОРОШО 1K") : Loc.T("ADJUST", "ПОПРАВИТЬ"));
                    }
                    else
                    {
                        isPerf = s.IsOptimalPace && s.IsOptimalAngle && s.SyncPct >= 75.0f && s.OverlapMs <= 5.0f;
                        isGood = !isPerf && (s.IsOptimalPace || s.IsOptimalAngle);
                        rating = isPerf ? Loc.T("PERFECT", "ИДЕАЛ") : (s.IsOptimalPace ? Loc.T("GOOD PACE", "РОВНЫЙ ТЕМП") : (s.IsOptimalAngle ? Loc.T("GOOD ANGLE", "РОВНЫЙ УГОЛ") : Loc.T("ADJUST", "ПОПРАВИТЬ")));
                    }
                    Color ratingCol = isPerf ? Theme.NeonGreen : (isGood ? Theme.NeonCyan : Theme.NeonOrange);

                    Theme.DrawText($"#{s.Index}", colX[0] + 5, ty, 9, Theme.TextWhite);
                    Theme.DrawText(Theme.TruncateText(keyLabel, colW[1] - 6, 9), colX[1] + 5, ty, 9, s.Key == "D" ? Theme.NeonOrange : Theme.NeonCyan);
                    Theme.DrawText($"{s.DurationMs:F0}ms", colX[2] + 5, ty, 9, Theme.TextWhite);
                    Theme.DrawText($"{s.TargetDurationMs:F0}ms", colX[3] + 5, ty, 9, Theme.TextMuted);
                    Theme.DrawText($"{paceErr:+0.0;-0.0;0.0}ms", colX[4] + 5, ty, 9, paceCol);
                    Theme.DrawText($"{s.AngleWidthDeg:F1}°", colX[5] + 5, ty, 9, angCol);
                    Theme.DrawText($"{s.SyncPct:F1}%", colX[6] + 5, ty, 9, syncCol);
                    Theme.DrawText(s.IsOneKey ? "0ms" : $"{s.OverlapMs:F0}ms", colX[7] + 5, ty, 9, overCol);
                    Theme.DrawText($"{s.DeadAirMs:F0}ms", colX[8] + 5, ty, 9, deadCol);
                    Theme.DrawText($"+{s.EstGain:F1}", colX[9] + 5, ty, 9, Theme.NeonBlue);
                    Theme.DrawText($"-{s.EstLoss:F2}", colX[10] + 5, ty, 9, Theme.NeonOrange);
                    Theme.DrawText(Theme.TruncateText(rating, colW[11] - 8, 9), colX[11] + 5, ty, 9, ratingCol);
                }
            }

            Theme.EndClip();

            if (maxScroll > 1f)
            {
                int sbX = tableX + tableW - 6;
                float thumbH = Math.Clamp((listH - 6) * ((listH - 6) / totalContentH), 24f, listH - 6);
                float thumbY = listY + 3 + (_historyScrollY / maxScroll) * (listH - 6 - thumbH);
                Theme.DrawVguiOutset(sbX, (int)thumbY, 5, (int)thumbH, Theme.BgDark);
            }
        }
    }
}
