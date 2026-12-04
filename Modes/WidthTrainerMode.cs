using System;
using System.Collections.Generic;
using System.Numerics;
using Raylib_cs;
using LJTrainer.Core;
using LJTrainer.UI;

namespace LJTrainer.Modes
{
    public struct WidthStrafeSample
    {
        public int Index;
        public bool IsRight;
        public float ActualWidthDeg;
        public float TargetWidthDeg;
        public float SyncPct;
        public float DurationMs;
        public float GainEffPct;
        public float SmoothnessPct;
        public float AngAvg;
        public float AngMax;
        public float ReversalLagMs;
        public bool IsHit;
        public bool IsOvershoot;
    }

    /// <summary>
    /// Dedicated CS2 KZ Strafe Width & Smoothness (GainEff) Trainer ("Держак ширины + плавность мыши").
    /// Trains BOTH exact angular sweep AND smooth constant-velocity optimal mouse movement (AngRatio ~ 0.00, GainEff 80-95%)
    /// using 1:1 CS2 sensitivity yaw scaling, a live Ghost Pacer, intra-strafe velocity profile graph, and A/D reversal lag readout.
    /// </summary>
    public class WidthTrainerMode
    {
        public bool IsTrainingRunning { get; set; } = false;

        // Target presets: fixed degrees or realistic CKZ 8-strafe LJ decay (calibrated to elite 280u jumps)
        private static readonly float[] FixedPresets = { 25f, 30f, 35f, 40f, 45f, 50f };
        private static readonly float[] DecaySequence = { 68f, 46f, 38f, 35f, 32f, 30f, 26f, 18f };
        private static readonly float[] TolerancePresets = { 3.0f, 5.0f, 8.0f };
        private static readonly float[] SpeedPresets = { 0.50f, 0.75f, 1.00f };

        private int _presetIndex = 2;      // Default 35 deg (0..5 fixed, 6 = LJ DECAY)
        private int _toleranceIndex = 1;   // Default +/-5 deg
        private int _speedIndex = 2;       // Default 1.0x real CKZ tempo
        private bool _ghostGuideEnabled = true;
        private bool _mouseOnlyDrill = true; // Default: pure mouse width & smoothness (no A/D required!)
        private int _decayStep = 0;

        // Active strafe tracking
        private bool? _activeDirRight = null;
        private float _currentSweepDeg = 0.0f;
        private float _currentTimer = 0.0f;
        private int _currentSyncTicks = 0;
        private int _currentTotalTicks = 0;
        private bool _hadStrafeKey = false;
        private float _timeSinceKey = 0.0f;
        private float _reverseAccumDeg = 0.0f;

        // Intra-strafe smoothness & GainEff physics tracking
        private float _smoothedOmegaDegSec = 0.0f;
        private readonly List<float> _curStrafeAngRatios = new(128);
        private readonly List<float> _curStrafeTickEffs = new(128);
        private float[] _lastStrafeProfile = Array.Empty<float>(); // Normalized 24-point AngRatio profile of last completed strafe
        private float _lastStrafeGainEff = 0f;
        private float _lastStrafeSmoothness = 0f;
        private float _lastStrafeAngAvg = 0f;
        private float _lastStrafeAngMax = 0f;
        private float _lastStrafeLagMs = 0f;
        private float _liveGainEff = 0f;
        private float _liveAngRatio = 0f;

        // A/D key reversal lag measurement (in ms vs mouse reversal)
        private bool? _lastKeyDirRight = null;
        private double _lastKeyFlipTime = -10.0;
        private double _lastMouseFlipTime = -10.0;
        private float _pendingReversalLagMs = 0f;
        private bool _hasPendingLag = false;

        // Visual indicator & feedback
        private float _displayAngleSigned = 0.0f;
        private float _ghostAngleSigned = 0.0f;
        private float _feedbackAnim = 0.0f;
        private string _feedbackMain = "";
        private string _feedbackSub = "";
        private Color _feedbackCol = Theme.NeonGreen;

        // Session statistics
        private readonly List<WidthStrafeSample> _samples = new();
        private const int MaxHistoryBars = 16;
        private int _totalStrafes = 0;
        private int _hitCount = 0;
        private int _hitStreak = 0;
        private int _bestStreak = 0;

        // Running L/R sums
        private float _leftSumDeg = 0f;
        private int _leftCount = 0;
        private float _rightSumDeg = 0f;
        private int _rightCount = 0;

        public bool IsDecayMode => _presetIndex == FixedPresets.Length;
        public float ToleranceDeg => TolerancePresets[_toleranceIndex];
        public float TempoScale => SpeedPresets[_speedIndex];

        public float CurrentTargetWidthDeg => IsDecayMode
            ? DecaySequence[_decayStep % DecaySequence.Length]
            : FixedPresets[_presetIndex];

        private float CurrentTargetDurationSec
        {
            get
            {
                float baseMs = Math.Clamp(AppConfig.Instance.TargetStrafeDurationMs, 65f, 145f);
                if (IsDecayMode)
                {
                    int step = _decayStep % DecaySequence.Length;
                    // S1 in CKZ is ~13.5% airtime (~105ms), S2-S7 ~92ms, S8 ~105ms
                    baseMs = step == 0 ? 105f : (step == 7 ? 102f : 92f);
                }
                return (baseMs / 1000.0f) / TempoScale;
            }
        }

        private float CurrentIdealOmegaDegSec => CurrentTargetWidthDeg / MathF.Max(0.04f, CurrentTargetDurationSec);

        public void Reset()
        {
            _activeDirRight = null;
            _currentSweepDeg = 0f;
            _currentTimer = 0f;
            _currentSyncTicks = 0;
            _currentTotalTicks = 0;
            _hadStrafeKey = false;
            _timeSinceKey = 0f;
            _reverseAccumDeg = 0f;
            _smoothedOmegaDegSec = 0f;
            _curStrafeAngRatios.Clear();
            _curStrafeTickEffs.Clear();
            _lastStrafeProfile = Array.Empty<float>();
            _lastStrafeGainEff = 0f;
            _lastStrafeSmoothness = 0f;
            _lastStrafeAngAvg = 0f;
            _lastStrafeAngMax = 0f;
            _lastStrafeLagMs = 0f;
            _liveGainEff = 0f;
            _liveAngRatio = 0f;
            _lastKeyDirRight = null;
            _lastKeyFlipTime = -10.0;
            _lastMouseFlipTime = -10.0;
            _pendingReversalLagMs = 0f;
            _hasPendingLag = false;
            _displayAngleSigned = 0f;
            _ghostAngleSigned = 0f;
            _decayStep = 0;
            _feedbackAnim = 0f;
            _feedbackMain = "";
            _feedbackSub = "";
            _samples.Clear();
            _totalStrafes = 0;
            _hitCount = 0;
            _hitStreak = 0;
            _bestStreak = 0;
            _leftSumDeg = 0f;
            _leftCount = 0;
            _rightSumDeg = 0f;
            _rightCount = 0;
        }

        public void Update(float frameDt)
        {
            var inp = InputManager.Instance;
            var cfg = AppConfig.Instance;
            float safeDt = Math.Clamp(frameDt, 0.0005f, 0.08f);
            double now = Raylib.GetTime();

            if (inp.KeyRestart)
            {
                Reset();
                return;
            }

            _feedbackAnim = MathF.Max(0f, _feedbackAnim - safeDt * 0.9f);

            if (!IsTrainingRunning || !inp.CursorLocked)
            {
                return;
            }

            float deltaYaw = inp.DeltaYawDegrees;
            float rawDeltaX = inp.RawDeltaX;

            bool keyEngaged = inp.KeyA || inp.KeyD;
            bool keyOverlap = inp.KeyA && inp.KeyD;
            if (keyEngaged)
            {
                _timeSinceKey = 0f;
                _hadStrafeKey = true;
            }
            else
            {
                _timeSinceKey += safeDt;
            }

            // Track exact A/D key flip timestamp for reversal lag measurement
            bool? curKeyDir = (inp.KeyD && !inp.KeyA) ? true : ((inp.KeyA && !inp.KeyD) ? false : null);
            if (curKeyDir != null && curKeyDir != _lastKeyDirRight)
            {
                _lastKeyDirRight = curKeyDir;
                _lastKeyFlipTime = now;
                if (now - _lastMouseFlipTime < 0.085)
                {
                    // Key switched AFTER mouse reversal -> positive lag (key late)
                    _pendingReversalLagMs = Math.Clamp((float)((now - _lastMouseFlipTime) * 1000.0), -80f, 80f);
                    _hasPendingLag = true;
                }
            }

            bool isMovingRight = deltaYaw > 0.025f || rawDeltaX > 0.5f;
            bool isMovingLeft = deltaYaw < -0.025f || rawDeltaX < -0.5f;
            bool isSync = _mouseOnlyDrill
                ? (isMovingLeft || isMovingRight)
                : ((inp.KeyA && !inp.KeyD && isMovingLeft) || (inp.KeyD && !inp.KeyA && isMovingRight));

            bool? dirNow = _activeDirRight;
            if (isMovingRight) dirNow = true;
            else if (isMovingLeft) dirNow = false;

            if (_activeDirRight == null && dirNow != null)
            {
                StartNewStrafe(dirNow.Value, keyEngaged, now);
            }
            else if (_activeDirRight != null && dirNow != null && dirNow != _activeDirRight)
            {
                // Jitter filter (1.0 deg) prevents 1-count mouse micro-jitter from falsely resetting a strafe sweep
                _reverseAccumDeg += MathF.Abs(deltaYaw);
                if (_reverseAccumDeg >= 1.0f)
                {
                    // Completed a strafe sweep -> always evaluate width, GainEff, smoothness (no forced A/D required)
                    bool valid = _currentTotalTicks >= 3 && _currentSweepDeg >= 6.0f;
                    if (valid)
                    {
                        FinalizeCompletedStrafe(cfg, _activeDirRight.Value);
                    }

                    // Measure reversal lag if key already switched right before mouse reversal (negative = key early)
                    _lastMouseFlipTime = now;
                    if (now - _lastKeyFlipTime < 0.085)
                    {
                        _pendingReversalLagMs = Math.Clamp((float)((_lastKeyFlipTime - now) * 1000.0), -80f, 80f);
                        _hasPendingLag = true;
                    }

                    float carryDeg = _reverseAccumDeg;
                    StartNewStrafe(dirNow.Value, keyEngaged, now);
                    _currentSweepDeg = carryDeg;
                    _displayAngleSigned = (dirNow.Value ? 1f : -1f) * carryDeg;
                    return;
                }
            }
            else if (dirNow != null && _activeDirRight != null && dirNow == _activeDirRight)
            {
                _reverseAccumDeg = 0f;
            }

            if (_activeDirRight != null)
            {
                _currentTimer += safeDt;
                float absDeltaYaw = MathF.Abs(deltaYaw);
                _currentSweepDeg += absDeltaYaw;
                _currentTotalTicks++;
                if (isSync) _currentSyncTicks++;

                float sign = _activeDirRight.Value ? 1f : -1f;
                _displayAngleSigned = sign * _currentSweepDeg;

                // Update smooth Ghost Pacer moving at exact optimal constant velocity omega_opt
                float targetW = CurrentTargetWidthDeg;
                float idealOmega = CurrentIdealOmegaDegSec;
                float ghostMag = Math.Min(targetW, idealOmega * _currentTimer);
                _ghostAngleSigned = sign * ghostMag;

                // Instantaneous turn velocity with fast 12ms EMA to filter raw USB jitter while preserving jerks/stalls
                float instOmega = absDeltaYaw / safeDt;
                float emaAlpha = 1.0f - MathF.Exp(-safeDt / 0.012f);
                _smoothedOmegaDegSec = _currentTotalTicks <= 1
                    ? instOmega
                    : (_smoothedOmegaDegSec + (instOmega - _smoothedOmegaDegSec) * emaAlpha);

                // CS2 CKZ AngRatio relative to ideal constant turn speed (0.00 = perfect!)
                float angRatio = Math.Clamp((_smoothedOmegaDegSec - idealOmega) / MathF.Max(10f, idealOmega), -1.0f, 1.2f);
                _liveAngRatio = angRatio;

                // Source 2 air-accel tick GainEff model (100% at AngRatio=0 + sync; drops on under-turn, steeper drop on over-turn, 0% on desync/overlap)
                float tickEff;
                if (!_mouseOnlyDrill && (!isSync || keyOverlap))
                {
                    tickEff = 0f;
                }
                else if (angRatio <= 0f)
                {
                    // Under-turning (too slow): smooth quadratic-linear rolloff matching CKZ telemetry
                    float u = -angRatio;
                    tickEff = Math.Clamp(100f * (1.0f - 0.78f * u - 0.18f * u * u), 0f, 100f);
                }
                else
                {
                    // Over-turning (jerky / too fast): steeper rolloff (past +0.65 hits BadAngle / Loss)
                    tickEff = Math.Clamp(100f * (1.0f - 1.20f * angRatio - 0.35f * angRatio * angRatio), 0f, 100f);
                }

                _curStrafeAngRatios.Add(angRatio);
                _curStrafeTickEffs.Add(tickEff);

                // Running live GainEff for immediate visual feedback
                float sumEff = 0f;
                for (int i = 0; i < _curStrafeTickEffs.Count; i++) sumEff += _curStrafeTickEffs[i];
                _liveGainEff = sumEff / _curStrafeTickEffs.Count;
            }
        }

        private void StartNewStrafe(bool dirRight, bool keyEngaged, double now)
        {
            _activeDirRight = dirRight;
            _currentSweepDeg = 0f;
            _currentTimer = 0f;
            _currentSyncTicks = 0;
            _currentTotalTicks = 0;
            _hadStrafeKey = keyEngaged;
            _reverseAccumDeg = 0f;
            _smoothedOmegaDegSec = 0f;
            _curStrafeAngRatios.Clear();
            _curStrafeTickEffs.Clear();
            _displayAngleSigned = 0f;
            _ghostAngleSigned = 0f;
            _lastMouseFlipTime = now;
        }

        private void FinalizeCompletedStrafe(AppConfig cfg, bool wasRight)
        {
            float target = CurrentTargetWidthDeg;
            float tol = ToleranceDeg;
            float actual = _currentSweepDeg;
            float diff = actual - target;
            bool isHit = MathF.Abs(diff) <= tol;
            bool isOver = diff > tol;
            float syncPct = _currentTotalTicks > 0 ? (float)_currentSyncTicks / _currentTotalTicks * 100f : 0f;

            // Compute GainEff, AngAvg, AngMax, Smoothness, and resampled 24-point velocity profile
            float gainEff = 0f, angAvg = 0f, angMax = -1f, smoothness = 0f;
            int n = _curStrafeAngRatios.Count;
            if (n > 0)
            {
                float sumEff = 0f, sumAng = 0f;
                for (int i = 0; i < n; i++)
                {
                    sumEff += _curStrafeTickEffs[i];
                    float ar = _curStrafeAngRatios[i];
                    sumAng += ar;
                    if (ar > angMax) angMax = ar;
                }
                gainEff = sumEff / n;
                angAvg = sumAng / n;

                // Smoothness: penalize both intra-strafe velocity variance (jerks/stalls) and spikes
                float varSum = 0f;
                for (int i = 0; i < n; i++)
                {
                    float d = _curStrafeAngRatios[i] - angAvg;
                    varSum += d * d;
                }
                float stdAng = MathF.Sqrt(varSum / n);
                smoothness = Math.Clamp(100f * (1.0f - stdAng * 1.45f), 0f, 100f);

                // Resample into 24 normalized points for crisp velocity profile graph
                const int bins = 24;
                var prof = new float[bins];
                for (int b = 0; b < bins; b++)
                {
                    float t = (bins > 1) ? (float)b / (bins - 1) : 0f;
                    float fIdx = t * (n - 1);
                    int lo = (int)MathF.Floor(fIdx);
                    int hi = Math.Min(n - 1, lo + 1);
                    float frac = fIdx - lo;
                    prof[b] = _curStrafeAngRatios[lo] * (1f - frac) + _curStrafeAngRatios[hi] * frac;
                }
                _lastStrafeProfile = prof;
            }

            float lagMs = _hasPendingLag ? _pendingReversalLagMs : 0f;
            _hasPendingLag = false;

            _lastStrafeGainEff = gainEff;
            _lastStrafeSmoothness = smoothness;
            _lastStrafeAngAvg = angAvg;
            _lastStrafeAngMax = angMax > -0.99f ? angMax : 0f;
            _lastStrafeLagMs = lagMs;

            _totalStrafes++;
            if (isHit)
            {
                _hitCount++;
                _hitStreak++;
                if (_hitStreak > _bestStreak) _bestStreak = _hitStreak;
            }
            else
            {
                _hitStreak = 0;
            }

            if (wasRight) { _rightSumDeg += actual; _rightCount++; }
            else { _leftSumDeg += actual; _leftCount++; }

            _samples.Add(new WidthStrafeSample
            {
                Index = _totalStrafes,
                IsRight = wasRight,
                ActualWidthDeg = actual,
                TargetWidthDeg = target,
                SyncPct = syncPct,
                DurationMs = _currentTimer * 1000f,
                GainEffPct = gainEff,
                SmoothnessPct = smoothness,
                AngAvg = angAvg,
                AngMax = _lastStrafeAngMax,
                ReversalLagMs = lagMs,
                IsHit = isHit,
                IsOvershoot = isOver
            });
            if (_samples.Count > MaxHistoryBars)
            {
                _samples.RemoveAt(0);
            }

            _feedbackMain = $"{actual:F1}° | EFF {gainEff:F0}%";
            if (isHit && gainEff >= 78f)
            {
                _feedbackSub = Loc.T($"CLEAN (ANG {angAvg:+0.00;-0.00})", $"ЧИСТО (ANG {angAvg:+0.00;-0.00})");
                _feedbackCol = Theme.HudGreen;
                if (cfg.AudioBiofeedback && cfg.SoundEnabled)
                    AudioEngine.PlayBiofeedback(AudioEngine.BiofeedbackTier.Clean);
            }
            else if (isHit)
            {
                _feedbackSub = angMax >= 0.30f
                    ? Loc.T("JERK START", "РЫВОК НА СТАРТЕ")
                    : (angAvg <= -0.20f ? Loc.T("TOO SLOW", "СЛИШКОМ МЕДЛ.") : Loc.T($"HIT ({diff:+0.0;-0.0}°)", $"ПОПАЛ ({diff:+0.0;-0.0}°)"));
                _feedbackCol = Theme.HudGold;
                if (cfg.AudioBiofeedback && cfg.SoundEnabled)
                    AudioEngine.PlayBiofeedback(AudioEngine.BiofeedbackTier.MinorDesync);
            }
            else if (isOver)
            {
                _feedbackSub = Loc.T($"OVER +{diff:F1}°", $"ПЕРЕКРУТ +{diff:F1}°");
                _feedbackCol = Theme.HudRed;
                if (cfg.AudioBiofeedback && cfg.SoundEnabled)
                    AudioEngine.PlayBiofeedback(AudioEngine.BiofeedbackTier.HardError);
            }
            else
            {
                _feedbackSub = Loc.T($"SHORT {diff:F1}°", $"НЕДОКРУТ {diff:F1}°");
                _feedbackCol = Theme.HudGold;
                if (cfg.AudioBiofeedback && cfg.SoundEnabled)
                    AudioEngine.PlayBiofeedback(AudioEngine.BiofeedbackTier.MinorDesync);
            }
            _feedbackAnim = 1.0f;

            if (IsDecayMode)
            {
                _decayStep = (_decayStep + 1) % DecaySequence.Length;
            }
        }

        public void Draw(int screenWidth, int screenHeight)
        {
            var cfg = AppConfig.Instance;
            float scale = Math.Clamp(cfg.UiScale, 0.85f, 1.25f);

            Theme.GetChromeMetrics(out _, out _, out int topChromeH, out int bottomBarH);
            int pad = 12;
            int areaX = pad;
            int areaY = topChromeH + pad;
            int areaW = Math.Max(400, screenWidth - pad * 2);
            int areaH = Math.Max(320, screenHeight - topChromeH - bottomBarH - pad * 2);

            int sideW = Math.Clamp((int)(296 * scale), 255, Math.Min(340, areaW / 3));
            int colGap = 12;
            int leftW = Math.Max(360, areaW - sideW - colGap);
            int rightX = areaX + leftW + colGap;

            // Left Column: Top recessed dark HUD Gauge (~50%), Bottom Split Charts (~50%)
            int gaugeH = Math.Clamp((int)(areaH * 0.48f), 195, 310);
            DrawWidthGauge(areaX, areaY, leftW, gaugeH, scale);

            int chartY = areaY + gaugeH + 10;
            int chartH = Math.Max(110, areaY + areaH - chartY);
            int splitGap = 10;
            int histW = (leftW - splitGap) / 2;
            int smoothW = leftW - splitGap - histW;

            DrawStrafeWidthChart(areaX, chartY, histW, chartH, scale);
            DrawVelocityProfileChart(areaX + histW + splitGap, chartY, smoothW, chartH, scale);

            // Right Column: Organized VGUI2 Control Deck (Target GroupBox + Options + Session Stats + Start/Reset)
            DrawControlSidebar(rightX, areaY, sideW, areaH, scale);
        }

        private void DrawControlSidebar(int x, int y, int w, int h, float scale)
        {
            int curY = y;
            int btnH = Math.Clamp((int)(26 * scale), 24, 30);
            int lblH = Theme.GetScaledFontSize(9);

            // 1. Target Parameters GroupBox (exact pre-calculated height so bottom border clears controls cleanly)
            int tgtBoxH = 18 + (lblH + 4) + 2 * (btnH + 2) + (btnH + 5) + (lblH + 3) + (btnH + 5) + (lblH + 3) + (btnH - 2) + 12;
            Theme.DrawVguiGroupBox(x, curY, w, tgtBoxH, Loc.T("Target Parameters", "Параметры цели"));
            {
                int ix = x + 10;
                int iw = w - 20;
                int iy = curY + 18;

                // Row 1 & 2: 6 angle presets (3 per row) + LJ Decay
                Theme.DrawText(Loc.T("Target sweep angle:", "Целевой угол стрейфа:"), ix, iy, 9, Theme.TextMuted);
                iy += Theme.GetScaledFontSize(9) + 4;

                int pGap = 4;
                int pW = (iw - pGap * 2) / 3;
                for (int r = 0; r < 2; r++)
                {
                    for (int c = 0; c < 3; c++)
                    {
                        int idx = r * 3 + c;
                        int bx = ix + c * (pW + pGap);
                        int bw = (c == 2) ? (iw - (pW + pGap) * 2) : pW;
                        if (Theme.DrawButton(bx, iy, bw, btnH - 2, $"{FixedPresets[idx]:F0}°", _presetIndex == idx, 10))
                        {
                            _presetIndex = idx;
                            _decayStep = 0;
                        }
                    }
                    iy += btnH + 2;
                }

                if (Theme.DrawButton(ix, iy, iw, btnH - 2, Loc.T("LJ Decay Sequence (68 -> 18°)", "Режим LJ Decay (68 -> 18°)"), IsDecayMode, 9))
                {
                    _presetIndex = FixedPresets.Length;
                    _decayStep = 0;
                }
                iy += btnH + 5;

                // Tolerance selector
                Theme.DrawText(Loc.T("Hit tolerance:", "Допуск попадания:"), ix, iy, 9, Theme.TextMuted);
                iy += Theme.GetScaledFontSize(9) + 3;
                string[] tolLabels = { "±3°", "±5°", "±8°" };
                _toleranceIndex = Theme.DrawSegmentedControl(ix, iy, iw, btnH - 2, tolLabels, _toleranceIndex, 10);
                iy += btnH + 5;

                // Tempo selector
                Theme.DrawText(Loc.T("Pacer tempo:", "Темп госта:"), ix, iy, 9, Theme.TextMuted);
                iy += Theme.GetScaledFontSize(9) + 3;
                string[] spdLabels = { "0.5x", "0.75x", "1.0x" };
                _speedIndex = Theme.DrawSegmentedControl(ix, iy, iw, btnH - 2, spdLabels, _speedIndex, 10);

                tgtBoxH = Math.Max(tgtBoxH, (iy + btnH + 8) - curY);
            }
            curY += tgtBoxH + 10;

            // 2. Drill Options GroupBox
            int optBoxH = (int)(74 * scale);
            Theme.DrawVguiGroupBox(x, curY, w, optBoxH, Loc.T("Drill Options", "Режим тренировки"));
            {
                int ix = x + 10;
                int iw = w - 20;
                int iy = curY + 18;
                int chkH = 22;

                if (Theme.DrawVguiCheckbox(ix, iy, iw, chkH, Loc.T("Mouse only (no A/D keys)", "Только мышь (без A/D)"), _mouseOnlyDrill, true, 10))
                    _mouseOnlyDrill = !_mouseOnlyDrill;
                iy += chkH + 4;

                if (Theme.DrawVguiCheckbox(ix, iy, iw, chkH, Loc.T("Show Ghost Pacer", "Показать гост-ориентир"), _ghostGuideEnabled, true, 10))
                    _ghostGuideEnabled = !_ghostGuideEnabled;
            }
            curY += optBoxH + 10;

            // 3. Bottom Action Buttons (Start/Pause + Reset) pinned cleanly to bottom of sidebar
            int actionH = (int)(32 * scale);
            int actionY = y + h - actionH;
            int halfW = (w - 6) / 2;

            string runLbl = IsTrainingRunning
                ? Loc.T("Pause [Space]", "Пауза [Space]")
                : Loc.T("Start [Space]", "Старт [Space]");
            if (Theme.DrawButton(x, actionY, halfW, actionH, runLbl, IsTrainingRunning, 10))
            {
                IsTrainingRunning = !IsTrainingRunning;
                InputManager.Instance.SetCursorLock(IsTrainingRunning);
            }
            if (Theme.DrawButton(x + halfW + 6, actionY, w - halfW - 6, actionH, Loc.T("Reset [R]", "Сброс [R]"), false, 10))
            {
                Reset();
            }

            // 4. Session Summary GroupBox filling remaining vertical space cleanly
            int statH = actionY - curY - 10;
            if (statH >= 74)
            {
                Theme.DrawVguiGroupBox(x, curY, w, statH, Loc.T("Session Summary", "Сводка сессии"));
                DrawSidebarStats(x + 10, curY + 18, w - 20, statH - 24, scale);
            }
        }

        private void DrawSidebarStats(int x, int y, int w, int h, float scale)
        {
            float hitRate = _totalStrafes > 0 ? (float)_hitCount / _totalStrafes * 100f : 0f;
            float avgWidth = 0f, stdDev = 0f, avgSync = 0f, avgEff = 0f, avgSmooth = 0f, avgAng = 0f;

            if (_samples.Count > 0)
            {
                float sumW = 0f, sumSync = 0f, sumEff = 0f, sumSm = 0f, sumAng = 0f;
                for (int i = 0; i < _samples.Count; i++)
                {
                    var s = _samples[i];
                    sumW += s.ActualWidthDeg;
                    sumSync += s.SyncPct;
                    sumEff += s.GainEffPct;
                    sumSm += s.SmoothnessPct;
                    sumAng += s.AngAvg;
                }
                int cnt = _samples.Count;
                avgWidth = sumW / cnt;
                avgSync = sumSync / cnt;
                avgEff = sumEff / cnt;
                avgSmooth = sumSm / cnt;
                avgAng = sumAng / cnt;

                float varSum = 0f;
                for (int i = 0; i < cnt; i++)
                {
                    float d = _samples[i].ActualWidthDeg - avgWidth;
                    varSum += d * d;
                }
                stdDev = MathF.Sqrt(varSum / cnt);
            }

            float leftAvg = _leftCount > 0 ? _leftSumDeg / _leftCount : 0f;
            float rightAvg = _rightCount > 0 ? _rightSumDeg / _rightCount : 0f;
            float lrBias = (_leftCount > 0 && _rightCount > 0) ? (rightAvg - leftAvg) : 0f;

            Theme.DrawVguiInset(x, y, w, h, Theme.BgDeepWell);
            int pad = 8;
            int ry = y + 6;
            int rowH = Math.Clamp((h - 10) / 5, 16, 24);

            void DrawStatRow(string label, string val, Color col)
            {
                if (ry + Theme.GetScaledFontSize(9) > y + h - 3) return;
                Theme.DrawText(label, x + pad, ry, 9, Theme.TextMuted);
                int vw = Theme.MeasureText(val, 10);
                Theme.DrawText(val, x + w - pad - vw, ry - 1, 10, col);
                ry += rowH;
            }

            DrawStatRow(Loc.T("Hits / Streak", "Попадания / серия"), $"{_hitCount}/{_totalStrafes} ({_hitStreak})", hitRate >= 75f ? Theme.NeonGreen : Theme.TextWhite);
            DrawStatRow(Loc.T("Avg Gain Eff", "Средний Gain Eff"), $"{avgEff:F0}% (ANG {avgAng:+0.00;-0.00})", avgEff >= 80f ? Theme.NeonGreen : (avgEff >= 65f ? Theme.NeonGold : Theme.NeonRed));
            DrawStatRow(Loc.T("Smoothness", "Плавность"), $"{avgSmooth:F0}%", avgSmooth >= 80f ? Theme.NeonGreen : Theme.NeonGold);
            DrawStatRow(Loc.T("A / D Width", "Ширина A / D"), $"{leftAvg:F0}° / {rightAvg:F0}° ({lrBias:+0.0;-0.0}°)", MathF.Abs(lrBias) <= 2.5f ? Theme.NeonGreen : Theme.NeonGold);
            string syncTxt = _mouseOnlyDrill ? Loc.T("Mouse Only", "Только мышь") : $"{avgSync:F0}% ({_lastStrafeLagMs:+0;-0;0}ms)";
            DrawStatRow(Loc.T("Sync / Lag", "Синхра / лаг"), syncTxt, _mouseOnlyDrill ? Theme.TextMuted : (avgSync >= 85f ? Theme.NeonGreen : Theme.NeonGold));
        }

        private void DrawWidthGauge(int x, int y, int w, int h, float scale)
        {
            Theme.DrawVguiScreen(x, y, w, h, withGrid: true);

            float target = CurrentTargetWidthDeg;
            float tol = ToleranceDeg;
            float idealOmega = CurrentIdealOmegaDegSec;

            // Top HUD header inside recessed dark viewport
            int padX = 16;
            int headY = y + 10;
            string modeTag = IsDecayMode
                ? Loc.T($"LJ DECAY S{_decayStep + 1}  |  TARGET {target:F0}° ±{tol:F0}°  ({idealOmega:F0}°/s)", $"LJ DECAY S{_decayStep + 1}  |  ЦЕЛЬ {target:F0}° ±{tol:F0}°  ({idealOmega:F0}°/с)")
                : Loc.T($"WIDTH + GAIN EFF  |  TARGET {target:F0}° ±{tol:F0}°  ({idealOmega:F0}°/s)", $"ШИРИНА + GAIN EFF  |  ЦЕЛЬ {target:F0}° ±{tol:F0}°  ({idealOmega:F0}°/с)");
            Theme.DrawText(Theme.TruncateText(modeTag, w - 140, 10), x + padX, headY, 10, Theme.HudMuted);

            string statusTxt = IsTrainingRunning ? Loc.T("LIVE", "АКТИВЕН") : Loc.T("PAUSED (PRESS SPACE)", "ПАУЗА (ПРОБЕЛ)");
            Color statusCol = IsTrainingRunning ? Theme.HudGreen : Theme.HudGold;
            int stW = Theme.MeasureText(statusTxt, 10);
            Theme.DrawText(statusTxt, x + w - padX - stW, headY, 10, statusCol);

            // Big Yaw Readout (left) + Live Telemetry Metrics (right)
            float curAbs = MathF.Abs(_displayAngleSigned);
            bool inZone = curAbs >= target - tol && curAbs <= target + tol;
            bool isOver = curAbs > target + tol;
            Color liveCol = isOver ? Theme.HudRed : (inZone ? Theme.HudGreen : Theme.HudGold);

            int readY = headY + Theme.GetScaledFontSize(10) + 10;
            string curStr = $"{(_displayAngleSigned >= 0f ? "+" : "")}{_displayAngleSigned:F1}°";
            Theme.DrawDisplayText(curStr, x + padX, readY, 26, liveCol);

            // Right summary metrics inside dark HUD
            float hitRate = _totalStrafes > 0 ? (float)_hitCount / _totalStrafes * 100f : 0f;
            float shownEff = (_activeDirRight != null && _currentTotalTicks > 1) ? _liveGainEff : _lastStrafeGainEff;
            int mx = x + w - padX;
            void DrawHudMetricRight(string lbl, string val, Color col)
            {
                int vw = Theme.MeasureDisplayText(val, 16);
                int lw = Theme.MeasureText(lbl, 8);
                int bw = Math.Max(vw, lw);
                mx -= bw;
                Theme.DrawText(lbl, mx + (bw - lw), readY, 8, Theme.HudMuted);
                Theme.DrawDisplayText(val, mx + (bw - vw), readY + 12, 16, col);
                mx -= 20;
            }

            DrawHudMetricRight(Loc.T("HIT RATE", "ПОПАДАНИЯ"), $"{hitRate:F0}%", hitRate >= 75f ? Theme.HudGreen : Theme.HudText);
            DrawHudMetricRight(Loc.T("SMOOTH", "ПЛАВНОСТЬ"), $"{_lastStrafeSmoothness:F0}%", _lastStrafeSmoothness >= 80f ? Theme.HudGreen : Theme.HudGold);
            DrawHudMetricRight("GAIN EFF", $"{shownEff:F0}%", shownEff >= 80f ? Theme.HudGreen : (shownEff >= 60f ? Theme.HudGold : Theme.HudRed));

            // Feedback badge centered between readout & metrics if active
            if (_feedbackAnim > 0.05f && !string.IsNullOrEmpty(_feedbackMain))
            {
                byte fbA = (byte)Math.Clamp(255 * _feedbackAnim, 0, 255);
                Color fbCol = new(_feedbackCol.R, _feedbackCol.G, _feedbackCol.B, fbA);
                string fbTxt = $"{_feedbackMain}  [{_feedbackSub}]";
                int fbw = Theme.MeasureText(fbTxt, 10);
                Theme.DrawText(fbTxt, x + (w - fbw) / 2, readY + 14, 10, fbCol);
            }

            // Wide Precision Horizontal Strafe Corridor
            int barX = x + padX + 8;
            int barW = w - (padX + 8) * 2;
            int centerX = barX + barW / 2;
            int barH = Math.Clamp((int)(38 * scale), 30, 44);
            int barY = y + h - barH - 28;

            float maxScaleDeg = MathF.Max(60f, target + 22f);
            float halfBarW = barW * 0.5f;
            float DegToX(float deg) => centerX + Math.Clamp(deg / maxScaleDeg, -1f, 1f) * halfBarW;

            Color barBg = Theme.IsFlatOled ? new Color((byte)6, (byte)6, (byte)6, (byte)255) : new Color((byte)12, (byte)15, (byte)11, (byte)255);
            Color barBdr = Theme.IsFlatOled ? new Color((byte)44, (byte)44, (byte)44, (byte)255) : new Color((byte)62, (byte)74, (byte)56, (byte)255);
            Raylib.DrawRectangle(barX, barY, barW, barH, barBg);
            Raylib.DrawRectangleLines(barX, barY, barW, barH, barBdr);

            float lOuter = DegToX(-(target + tol));
            float lInner = DegToX(-(target - tol));
            float rInner = DegToX(target - tol);
            float rOuter = DegToX(target + tol);

            Color zoneFill = Theme.IsFlatOled ? new Color((byte)255, (byte)255, (byte)255, (byte)24) : new Color((byte)116, (byte)196, (byte)82, (byte)55);
            Color zoneEdge = Theme.HudGreen;

            Raylib.DrawRectangle((int)lOuter, barY + 1, Math.Max(2, (int)(lInner - lOuter)), barH - 2, zoneFill);
            Raylib.DrawLine((int)lOuter, barY, (int)lOuter, barY + barH, zoneEdge);
            Raylib.DrawLine((int)lInner, barY, (int)lInner, barY + barH, zoneEdge);
            int lTargetX = (int)DegToX(-target);
            Raylib.DrawLine(lTargetX, barY - 4, lTargetX, barY + barH + 4, Theme.HudGreen);

            Raylib.DrawRectangle((int)rInner, barY + 1, Math.Max(2, (int)(rOuter - rInner)), barH - 2, zoneFill);
            Raylib.DrawLine((int)rInner, barY, (int)rInner, barY + barH, zoneEdge);
            Raylib.DrawLine((int)rOuter, barY, (int)rOuter, barY + barH, zoneEdge);
            int rTargetX = (int)DegToX(target);
            Raylib.DrawLine(rTargetX, barY - 4, rTargetX, barY + barH + 4, Theme.HudGreen);

            // Overshoot danger zones
            Color overFill = Theme.IsFlatOled ? new Color((byte)255, (byte)255, (byte)255, (byte)10) : new Color((byte)220, (byte)65, (byte)60, (byte)32);
            Raylib.DrawRectangle(barX + 1, barY + 1, Math.Max(0, (int)lOuter - barX - 1), barH - 2, overFill);
            Raylib.DrawRectangle((int)rOuter, barY + 1, Math.Max(0, barX + barW - (int)rOuter - 1), barH - 2, overFill);

            // Center 0 deg line
            Raylib.DrawLine(centerX, barY - 5, centerX, barY + barH + 5, Theme.HudMuted);

            int curPx = (int)DegToX(_displayAngleSigned);
            if (_displayAngleSigned > 0.1f)
                Raylib.DrawRectangle(centerX, barY + 5, Math.Max(2, curPx - centerX), barH - 10, new Color(liveCol.R, liveCol.G, liveCol.B, (byte)145));
            else if (_displayAngleSigned < -0.1f)
                Raylib.DrawRectangle(curPx, barY + 5, Math.Max(2, centerX - curPx), barH - 10, new Color(liveCol.R, liveCol.G, liveCol.B, (byte)145));

            // Ghost Pacer bracket
            if (_ghostGuideEnabled && _activeDirRight != null)
            {
                int ghostPx = (int)DegToX(_ghostAngleSigned);
                int ghostHalfW = Math.Max(6, (int)(halfBarW * 0.045f));
                bool onPace = Math.Abs(curPx - ghostPx) <= ghostHalfW + 3;
                Color gCol = onPace ? Theme.HudGreen : Theme.HudGold;
                Raylib.DrawRectangle(ghostPx - ghostHalfW, barY + 1, ghostHalfW * 2, barH - 2, new Color(gCol.R, gCol.G, gCol.B, (byte)50));
                Raylib.DrawRectangleLines(ghostPx - ghostHalfW, barY + 1, ghostHalfW * 2, barH - 2, gCol);
                Raylib.DrawLine(ghostPx, barY - 3, ghostPx, barY + barH + 3, gCol);
            }

            // Crisp live mouse needle cursor
            Raylib.DrawRectangle(curPx - 2, barY - 3, 4, barH + 6, Theme.HudText);

            // Bottom scale labels
            int lblY = barY + barH + 6;
            string lLbl = $"[A] -{target:F0}°";
            string rLbl = $"+{target:F0}° [D]";
            string cLbl = "0°";
            Theme.DrawText(lLbl, lTargetX - Theme.MeasureText(lLbl, 9) / 2, lblY, 9, Theme.HudGreen);
            Theme.DrawText(rLbl, rTargetX - Theme.MeasureText(rLbl, 9) / 2, lblY, 9, Theme.HudGreen);
            Theme.DrawText(cLbl, centerX - Theme.MeasureText(cLbl, 9) / 2, lblY, 9, Theme.HudMuted);
        }

        private void DrawStrafeWidthChart(int x, int y, int w, int h, float scale)
        {
            Theme.DrawVguiScreen(x, y, w, h, withGrid: false);

            string title = Loc.T($"WIDTH HISTORY ({_samples.Count}/{MaxHistoryBars})", $"ИСТОРИЯ ШИРИНЫ ({_samples.Count}/{MaxHistoryBars})");
            Theme.DrawText(title, x + 10, y + 8, 9, Theme.HudMuted);

            int padL = (int)(36 * scale);
            int padR = 12;
            int padT = 26;
            int padB = 22;
            int plotX = x + padL;
            int plotY = y + padT;
            int plotW = Math.Max(60, w - padL - padR);
            int plotH = Math.Max(40, h - padT - padB);

            float maxDeg = MathF.Max(65f, CurrentTargetWidthDeg + 25f);
            float DegToY(float deg) => plotY + plotH - Math.Clamp(deg / maxDeg, 0f, 1f) * plotH;

            for (float d = 20f; d <= maxDeg; d += 20f)
            {
                int gy = (int)DegToY(d);
                Color gridLine = Theme.IsFlatOled ? new Color((byte)42, (byte)42, (byte)42, (byte)120) : new Color((byte)95, (byte)110, (byte)85, (byte)55);
                Raylib.DrawLine(plotX, gy, plotX + plotW, gy, gridLine);
                string dLbl = $"{d:F0}°";
                Theme.DrawText(dLbl, plotX - Theme.MeasureText(dLbl, 8) - 5, gy - 5, 8, Theme.HudMuted);
            }

            if (!IsDecayMode)
            {
                float t = CurrentTargetWidthDeg;
                float tol = ToleranceDeg;
                int yHi = (int)DegToY(t + tol);
                int yLo = (int)DegToY(t - tol);
                int yMid = (int)DegToY(t);
                Color bandFill = Theme.IsFlatOled ? new Color((byte)255, (byte)255, (byte)255, (byte)18) : new Color((byte)116, (byte)196, (byte)82, (byte)36);
                Color midCol = Theme.IsFlatOled ? new Color((byte)220, (byte)220, (byte)220, (byte)170) : new Color((byte)132, (byte)220, (byte)98, (byte)165);
                Raylib.DrawRectangle(plotX, yHi, plotW, Math.Max(2, yLo - yHi), bandFill);
                Raylib.DrawLine(plotX, yMid, plotX + plotW, yMid, midCol);
            }

            if (_samples.Count == 0)
            {
                string msg = IsTrainingRunning
                    ? Loc.T("Start strafing to log sweep history", "Делайте стрейфы — здесь история ширины")
                    : Loc.T("Press Space to start mouse capture", "Нажмите Пробел для старта");
                string tr = Theme.TruncateText(msg, plotW - 8, 9);
                Theme.DrawText(tr, plotX + (plotW - Theme.MeasureText(tr, 9)) / 2, plotY + plotH / 2 - 5, 9, Theme.HudMuted);
                return;
            }

            int slotCount = MaxHistoryBars;
            float slotW = (float)plotW / slotCount;
            int barGap = Math.Max(3, (int)(slotW * 0.22f));
            int barW = Math.Max(6, (int)slotW - barGap);

            Theme.BeginClip(plotX, plotY - 12, plotW, plotH + padB + 10);
            for (int i = 0; i < _samples.Count; i++)
            {
                var s = _samples[i];
                int bx = plotX + (int)(i * slotW) + barGap / 2;
                int topBarY = (int)DegToY(s.ActualWidthDeg);
                int barH = Math.Max(2, (plotY + plotH) - topBarY);

                Color barCol = s.IsHit ? Theme.HudGreen : (s.IsOvershoot ? Theme.HudRed : Theme.HudGold);
                Raylib.DrawRectangle(bx, topBarY, barW, barH, new Color(barCol.R, barCol.G, barCol.B, (byte)175));
                Raylib.DrawRectangleLines(bx, topBarY, barW, barH, barCol);

                if (IsDecayMode)
                {
                    int tyMark = (int)DegToY(s.TargetWidthDeg);
                    Raylib.DrawLine(bx - 2, tyMark, bx + barW + 2, tyMark, Theme.HudText);
                }

                string vStr = $"{s.ActualWidthDeg:F0}";
                int vw = Theme.MeasureText(vStr, 8);
                Theme.DrawText(vStr, bx + (barW - vw) / 2, Math.Max(plotY - 10, topBarY - 11), 8, barCol);

                string dStr = s.IsRight ? "D" : "A";
                int dw = Theme.MeasureText(dStr, 8);
                Theme.DrawText(dStr, bx + (barW - dw) / 2, plotY + plotH + 3, 8, s.IsRight ? Theme.HudText : Theme.HudMuted);
            }
            Theme.EndClip();
        }

        private void DrawVelocityProfileChart(int x, int y, int w, int h, float scale)
        {
            Theme.DrawVguiScreen(x, y, w, h, withGrid: true);

            string title = _lastStrafeProfile.Length > 0
                ? Loc.T($"SMOOTHNESS (EFF {_lastStrafeGainEff:F0}% | ANG {_lastStrafeAngAvg:+0.00;-0.00})", $"ПЛАВНОСТЬ (EFF {_lastStrafeGainEff:F0}% | ANG {_lastStrafeAngAvg:+0.00;-0.00})")
                : Loc.T("SMOOTHNESS PROFILE (TURN VELOCITY)", "ПРОФИЛЬ ПЛАВНОСТИ (СКОРОСТЬ МЫШИ)");
            Theme.DrawText(Theme.TruncateText(title, w - 20, 9), x + 10, y + 8, 9, Theme.HudMuted);

            int padL = (int)(44 * scale);
            int padR = 12;
            int padT = 26;
            int padB = 22;
            int plotX = x + padL;
            int plotY = y + padT;
            int plotW = Math.Max(60, w - padL - padR);
            int plotH = Math.Max(40, h - padT - padB);

            const float minR = -0.75f;
            const float maxR = 0.75f;
            float RatioToY(float r) => plotY + plotH - Math.Clamp((r - minR) / (maxR - minR), 0f, 1f) * plotH;

            int yOptHi = (int)RatioToY(0.15f);
            int yOptLo = (int)RatioToY(-0.15f);
            int yZero = (int)RatioToY(0.0f);
            Color optFill = Theme.IsFlatOled ? new Color((byte)255, (byte)255, (byte)255, (byte)18) : new Color((byte)116, (byte)196, (byte)82, (byte)38);
            Color optLine = Theme.IsFlatOled ? new Color((byte)220, (byte)220, (byte)220, (byte)170) : new Color((byte)132, (byte)220, (byte)98, (byte)170);
            Raylib.DrawRectangle(plotX, yOptHi, plotW, Math.Max(2, yOptLo - yOptHi), optFill);
            Raylib.DrawLine(plotX, yZero, plotX + plotW, yZero, optLine);

            int yOver = (int)RatioToY(0.40f);
            int yUnder = (int)RatioToY(-0.40f);
            Color overLine = Theme.IsFlatOled ? new Color((byte)110, (byte)110, (byte)110, (byte)130) : new Color((byte)232, (byte)92, (byte)82, (byte)100);
            Color underLine = Theme.IsFlatOled ? new Color((byte)90, (byte)90, (byte)90, (byte)130) : new Color((byte)232, (byte)214, (byte)78, (byte)100);
            Raylib.DrawLine(plotX, yOver, plotX + plotW, yOver, overLine);
            Raylib.DrawLine(plotX, yUnder, plotX + plotW, yUnder, underLine);

            string lblFast = Loc.T("JERK", "РЫВОК");
            string lblMid = Loc.T("IDEAL", "ИДЕАЛ");
            string lblSlow = Loc.T("SLOW", "МЕДЛ.");
            Theme.DrawText(lblFast, plotX - Theme.MeasureText(lblFast, 7) - 4, yOver - 4, 7, Theme.HudRed);
            Theme.DrawText(lblMid, plotX - Theme.MeasureText(lblMid, 7) - 4, yZero - 4, 7, Theme.HudGreen);
            Theme.DrawText(lblSlow, plotX - Theme.MeasureText(lblSlow, 7) - 4, yUnder - 4, 7, Theme.HudGold);

            string xStart = Loc.T("START", "СТАРТ");
            string xMid = Loc.T("MID", "СЕРЕДИНА");
            string xEnd = Loc.T("FLIP", "СМЕНА");
            Theme.DrawText(xStart, plotX, plotY + plotH + 4, 7, Theme.HudMuted);
            Theme.DrawText(xMid, plotX + (plotW - Theme.MeasureText(xMid, 7)) / 2, plotY + plotH + 4, 7, Theme.HudMuted);
            Theme.DrawText(xEnd, plotX + plotW - Theme.MeasureText(xEnd, 7), plotY + plotH + 4, 7, Theme.HudMuted);

            if (_lastStrafeProfile.Length < 2)
            {
                string msg = Loc.T("Keep curve inside target corridor", "Держите линию в целевом коридоре");
                string trunc = Theme.TruncateText(msg, plotW - 8, 8);
                int msgY = Math.Min(plotY + plotH - Theme.GetScaledFontSize(8) - 4, yOptLo + 6);
                Theme.DrawText(trunc, plotX + (plotW - Theme.MeasureText(trunc, 8)) / 2, msgY, 8, Theme.HudMuted);
                return;
            }

            Theme.BeginClip(plotX, plotY, plotW, plotH);
            int n = _lastStrafeProfile.Length;
            for (int i = 0; i < n - 1; i++)
            {
                float x0 = plotX + (float)i / (n - 1) * plotW;
                float x1 = plotX + (float)(i + 1) / (n - 1) * plotW;
                float r0 = _lastStrafeProfile[i];
                float r1 = _lastStrafeProfile[i + 1];
                float midR = (r0 + r1) * 0.5f;
                Color segCol = MathF.Abs(midR) <= 0.16f
                    ? Theme.HudGreen
                    : (midR > 0.25f ? Theme.HudRed : Theme.HudGold);
                Raylib.DrawLineEx(new Vector2(x0, RatioToY(r0)), new Vector2(x1, RatioToY(r1)), 2.2f, segCol);
            }
            Theme.EndClip();
        }
    }
}
