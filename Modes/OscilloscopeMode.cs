using System;
using System.Collections.Generic;
using System.Linq;
using Raylib_cs;
using LJTrainer.Core;
using LJTrainer.UI;

namespace LJTrainer.Modes
{
    public class OscilloscopeMode
    {
        private readonly List<WavePoint> _history = new(MaxHistory + 1);
        private const int MaxHistory = 240;

        private float _liveSyncPct = 0;
        private float _liveGain = 0;
        private float _liveOverlapMs = 0;
        private float _liveDeadAirMs = 0;
        private float _overlapBuzzCooldown = 0;

        public void Reset()
        {
            _history.Clear();
            _liveSyncPct = 0;
            _liveGain = 0;
            _liveOverlapMs = 0;
            _liveDeadAirMs = 0;
            _overlapBuzzCooldown = 0;
        }

        public void Update(float frameDt)
        {
            float safeDt = Math.Clamp(frameDt, 0.001f, 0.05f);
            if (_overlapBuzzCooldown > 0) _overlapBuzzCooldown -= safeDt;

            var inp = InputManager.Instance;
            var cfg = AppConfig.Instance;

            float deltaYaw = inp.DeltaYawDegrees; // > 0 = RIGHT (D), < 0 = LEFT (A)
            float yawVelDegPerSec = deltaYaw / safeDt;

            bool effA = inp.EffectiveKeyA;
            bool effD = inp.EffectiveKeyD;
            bool isOverlap = cfg.Technique == StrafeTechnique.Classic && inp.KeyA && inp.KeyD;
            bool isTurning = MathF.Abs(deltaYaw) > 0.015f;
            bool isDeadAir = !effA && !effD && isTurning;
            bool isSync = (effA && !effD && deltaYaw < -0.015f) || (effD && !effA && deltaYaw > 0.015f);

            // Analytical instantaneous scalar speed gain per second at ~300 u/s
            float instantGainPerSec = 0;
            if (isSync && isTurning)
            {
                const float refSpeed = 300.0f;
                float a = MathF.Min(cfg.WishSpeed, cfg.AirAccelerate * cfg.WishSpeed * (1.0f / 128.0f));
                float maxTickGain = MathF.Sqrt(refSpeed * refSpeed + 2.0f * a * cfg.WishSpeed - a * a) - refSpeed;
                instantGainPerSec = maxTickGain * 128.0f;
            }

            if (isOverlap && inp.CursorLocked && cfg.SoundEnabled && _overlapBuzzCooldown <= 0f)
            {
                AudioEngine.PlayOverlapBuzz();
                _overlapBuzzCooldown = 0.14f;
            }

            _history.Add(new WavePoint
            {
                MouseYawVelocity = yawVelDegPerSec,
                KeyA = effA,
                KeyD = effD,
                IsSync = isSync,
                IsOverlap = isOverlap,
                IsDeadAir = isDeadAir,
                InstantGain = instantGainPerSec,
                Dt = safeDt
            });

            if (_history.Count > MaxHistory)
            {
                _history.RemoveAt(0);
            }

            // Compute rolling stats over last ~0.5s without per-frame LINQ allocations
            int count = _history.Count;
            if (count > 5)
            {
                int window = Math.Min(72, count);
                int start = count - window;
                int activeCount = 0;
                int syncCount = 0;
                float gainSum = 0f;
                float overlapSec = 0f;
                float deadAirSec = 0f;

                for (int i = start; i < count; i++)
                {
                    var p = _history[i];
                    if (p.KeyA || p.KeyD || p.IsDeadAir) activeCount++;
                    if (p.IsSync) syncCount++;
                    gainSum += p.InstantGain;
                    if (p.IsOverlap) overlapSec += p.Dt;
                    if (p.IsDeadAir) deadAirSec += p.Dt;
                }

                _liveSyncPct = activeCount > 0 ? ((float)syncCount / activeCount) * 100.0f : 0f;
                _liveGain = gainSum / window;
                _liveOverlapMs = overlapSec * 1000.0f;
                _liveDeadAirMs = deadAirSec * 1000.0f;
            }
        }

        public void Draw(int screenWidth, int screenHeight)
        {
            float scale = AppConfig.Instance.UiScale;
            int margin = (int)(16 * scale);
            int topBarY = (int)(46 * scale);

            int oscW = screenWidth - margin * 2;
            int oscH = screenHeight - topBarY - (int)(34 * scale);

            OscilloscopeView.Draw(_history, margin, topBarY, oscW, oscH, _liveSyncPct, _liveGain, _liveOverlapMs, _liveDeadAirMs);
        }
    }
}
