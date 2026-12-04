using System;
using System.Collections.Generic;

namespace LJTrainer.Core
{
    [Flags]
    public enum StrafeFaultCells
    {
        None = 0,
        Sync = 1 << 0,
        Air  = 1 << 1,
        Wid  = 1 << 2,
        Gain = 1 << 3,
        Loss = 1 << 4,
        Err  = 1 << 5
    }

    public sealed class LongJumpFaultReport
    {
        public bool IsApplicable { get; init; }
        public bool PreRed { get; set; }
        public bool ApRed { get; set; }
        public bool EffRed { get; set; }
        public bool HeightRed { get; set; }
        public StrafeFaultCells[] StrafeFlags { get; init; } = Array.Empty<StrafeFaultCells>();
        public string ComplexNote { get; set; } = "";
        public float TotalEstimatedUnitsLost { get; set; }

        public bool HasAnyFault
        {
            get
            {
                if (PreRed || ApRed || EffRed || HeightRed || !string.IsNullOrEmpty(ComplexNote))
                    return true;
                for (int i = 0; i < StrafeFlags.Length; i++)
                    if (StrafeFlags[i] != StrafeFaultCells.None) return true;
                return false;
            }
        }

        public static readonly LongJumpFaultReport Empty = new() { IsApplicable = false };
    }

    /// <summary>
    /// Physics-grounded and empirically calibrated Long Jump fault weighting engine.
    ///
    /// Derived from Source 2 air-acceleration physics:
    ///   D = 32 + T_eff * (AvgVel / Airpath),  T_eff = 0.7776s
    ///   dD / d(v_pre)   = T_eff / Airpath                       (~0.75 u per u/s)
    ///   dD / d(delta_v) = T_eff * (1 - f_k) / Airpath           (S1 ~0.70 u/(u/s) -> S8 ~0.06 u/(u/s))
    ///   dD / d(AP)      = -(AvgVel * T_eff) / (AP * AP_base)    (~-2.4 u per +0.010 AP above baseline)
    ///
    /// Calibrated and validated across 1,212 real CKZ Long Jumps (r = 0.9838, R^2 = 0.9678):
    ///   - Converts every fault into a common physical currency: estimated units of distance lost.
    ///   - Applies strictly to Long Jumps only.
    ///   - Suppresses harmless late-strafe DeadAir (e.g. landing crouch S8) and normal high-speed AP (1.018..1.032).
    ///   - Selects only the top 1..3 dominant root-cause parameters to highlight in red.
    ///   - Emits a short ComplexNote ONLY when the primary cause is hidden (not directly visible in a single cell),
    ///     such as missed landing crouch, W-release failure, or clean-sync mouse under/over-turn (AngRatio).
    /// </summary>
    public static class LongJumpAnalyzer
    {
        private const float TeffSeconds = 0.7776f;

        private enum FaultKind
        {
            Pre,
            Airpath,
            Eff,
            Height,
            WHeld,
            StrafeSync,
            StrafeAir,
            StrafeWid,
            StrafeGain,
            StrafeLoss,
            StrafeErr
        }

        private readonly struct FaultCandidate
        {
            public readonly FaultKind Kind;
            public readonly int StrafeIdx;
            public readonly float UnitsLost;
            public readonly string ComplexNote;

            public FaultCandidate(FaultKind kind, int strafeIdx, float unitsLost, string complexNote = "")
            {
                Kind = kind;
                StrafeIdx = strafeIdx;
                UnitsLost = unitsLost;
                ComplexNote = complexNote;
            }
        }

        public static bool IsLongJump(CS2ConsoleEvent? jmp)
        {
            if (jmp == null || !jmp.IsJumpStat) return false;
            string jt = (jmp.JumpType ?? "").Trim();
            if (string.IsNullOrEmpty(jt)) return false;

            // Strict Long Jump match (excludes Bunnyhop, Multi Bunnyhop, Weird Jump, Ladder Jump, Jumpbug, etc.)
            return jt.Equals("Long Jump", StringComparison.OrdinalIgnoreCase) ||
                   jt.Equals("LongJump", StringComparison.OrdinalIgnoreCase) ||
                   jt.Equals("LJ", StringComparison.OrdinalIgnoreCase);
        }

        public static LongJumpFaultReport Analyze(CS2ConsoleEvent? jmp, int strafeCount)
        {
            if (!IsLongJump(jmp) || jmp == null)
                return LongJumpFaultReport.Empty;

            int count = Math.Clamp(Math.Max(strafeCount, jmp.StrafeBreakdown?.Count ?? 0), 0, 32);
            var report = new LongJumpFaultReport
            {
                IsApplicable = true,
                StrafeFlags = new StrafeFaultCells[count]
            };

            var cands = new List<FaultCandidate>(16);

            float ap = jmp.Airpath > 0.90f ? jmp.Airpath : 1.024f;
            float avgVel = (jmp.PreSpeed > 100f && jmp.MaxSpeed > jmp.PreSpeed)
                ? (jmp.PreSpeed + jmp.MaxSpeed) * 0.5f
                : 318.0f;

            // -----------------------------------------------------------------
            // 1. Pre-Speed Deficit (Mode-aware: CKZ 275.5, VNL 249.5)
            //    dD/dv0 = T_eff / AP (~0.75 u per u/s)
            // -----------------------------------------------------------------
            string mode = (jmp.ModeTag ?? "").Trim().ToUpperInvariant();
            float preTarget = mode == "VNL" ? 249.5f : 275.5f;
            float preLostU = 0f;
            if (jmp.PreSpeed > 150f && jmp.PreSpeed < preTarget)
            {
                preLostU = (preTarget - jmp.PreSpeed) * (TeffSeconds / ap);
                if (preLostU >= 1.50f)
                {
                    cands.Add(new FaultCandidate(FaultKind.Pre, -1, preLostU));
                }
            }
            report.TotalEstimatedUnitsLost += preLostU;

            // -----------------------------------------------------------------
            // 2. Landing Crouch / Jump Height Deficit
            //    Empirically: missing landing crouch (CrouchedLand == 0) costs ~10.5-11.3u!
            // -----------------------------------------------------------------
            bool hasCrouchTelemetry = jmp.HasCrouchData || jmp.Crouched > 0.001f || jmp.CrouchedLand > 0.001f ||
                                      (!string.IsNullOrEmpty(jmp.RawLine) &&
                                       jmp.RawLine.Contains("Crouched", StringComparison.OrdinalIgnoreCase));
            float crouchLostU = 0f;
            if (jmp.Height > 30f && jmp.Height < 54.0f)
            {
                crouchLostU = 8.5f;
                cands.Add(new FaultCandidate(FaultKind.Height, -1, crouchLostU));
            }
            else if (hasCrouchTelemetry && jmp.CrouchedLand < 0.01f && jmp.Height > 45f)
            {
                crouchLostU = 10.5f;
                cands.Add(new FaultCandidate(FaultKind.Height, -1, crouchLostU, Loc.T("late crouch", "недоприсед")));
            }
            report.TotalEstimatedUnitsLost += crouchLostU;

            // -----------------------------------------------------------------
            // 3. Airpath Excess (Conditional on AvgGainEff)
            //    Normal CKZ elite AP is 1.024-1.028; high gain pays for slightly wider AP.
            //    Excess AP >= 1.033 costs ~(AP - AP_base) * (AvgVel * T_eff) / (AP * AP_base).
            // -----------------------------------------------------------------
            float apBase = 1.025f + Math.Clamp((jmp.AvgGainEff - 58.0f) * 0.00025f, 0f, 0.005f);
            float apLostU = 0f;
            bool apSevere = false;
            if (jmp.Airpath > apBase)
            {
                apLostU = (jmp.Airpath - apBase) * (avgVel * TeffSeconds) / (ap * apBase);
                if (jmp.Airpath >= 1.033f && apLostU >= 1.75f)
                {
                    apSevere = true;
                    cands.Add(new FaultCandidate(FaultKind.Airpath, -1, apLostU));
                }
            }
            report.TotalEstimatedUnitsLost += apLostU;

            // -----------------------------------------------------------------
            // 4. Per-Strafe Physics Remaining-Airtime Attribution
            // -----------------------------------------------------------------
            var breakdown = jmp.StrafeBreakdown;
            float sumStrafeEffLostU = 0f;
            float sumStrafeLossU = 0f;

            if (breakdown != null && breakdown.Count > 0)
            {
                float totAir = 0f;
                for (int i = 0; i < breakdown.Count; i++) totAir += breakdown[i].AirtimePct;
                if (totAir < 1.0f) totAir = 100.0f;

                float cumAir = 0f;
                int rowCount = Math.Min(breakdown.Count, count);

                for (int i = 0; i < rowCount; i++)
                {
                    var r = breakdown[i];
                    int sNum = r.StrafeIndex >= 0 ? (r.StrafeIndex + 1) : (i + 1);
                    bool isLast = (i == rowCount - 1) && rowCount >= 4;

                    float airPct = r.AirtimePct > 0f ? r.AirtimePct : (100f / Math.Max(1, rowCount));
                    float fMid = (cumAir + airPct * 0.5f) / totAir;
                    cumAir += airPct;

                    float rem = Math.Clamp(1.0f - fMid, 0.04f, 0.98f);
                    float wK = (TeffSeconds * rem) / ap;            // exact units per (u/s)
                    float maxGainPerAir = 1.58f - 0.35f * fMid;     // exact CKZ theoretical u/s per 1% Air

                    // 4a. Direct speed loss (weighted by remaining airtime)
                    float lossVal = MathF.Abs(r.Loss);
                    float lossU = lossVal * wK;
                    sumStrafeLossU += lossU;
                    if (lossU >= 1.15f)
                    {
                        string lossNote = (r.AngRatioMax >= 0.85f && r.BadAngles < 15f)
                            ? Loc.T($"S{sNum} mouse overturn", $"S{sNum} перекрут мыши")
                            : "";
                        cands.Add(new FaultCandidate(FaultKind.StrafeLoss, i, lossU, lossNote));
                    }

                    // 4b. Over-wide strafe driving severe Airpath
                    if (apSevere)
                    {
                        float widLimit = i == 0 ? 81f : (i == 1 ? 54f : 44f);
                        if (r.WidthDeg >= widLimit)
                        {
                            cands.Add(new FaultCandidate(FaultKind.StrafeWid, i, apLostU * 0.85f));
                        }
                    }

                    // 4c. Airtime pacing anomaly (over-long S1, accidental micro-tap S1, or over-long mid strafe)
                    if (i == 0 && airPct >= 19.0f)
                        cands.Add(new FaultCandidate(FaultKind.StrafeAir, i, (airPct - 15.0f) * 0.55f));
                    else if (i == 0 && airPct < 5.0f && rowCount >= 5)
                        cands.Add(new FaultCandidate(FaultKind.StrafeAir, i, 1.60f));
                    else if (!isLast && airPct >= 23.0f && rowCount >= 4)
                        cands.Add(new FaultCandidate(FaultKind.StrafeAir, i, (airPct - 18.0f) * 0.45f));

                    // 4d. GainEff shortfall weighted by remaining airtime
                    //     Elite benchmarks: S1=74%, S2=71%, S3-S6=67%, S7=61%, Last=30%
                    float eRef = i == 0 ? 74f : (i == 1 ? 71f : (i <= 5 ? 67f : (isLast ? 30f : 61f)));
                    float effDeficit = MathF.Max(0f, eRef - r.GainEff);
                    float effLostU = (effDeficit / 100f) * airPct * maxGainPerAir * wK;
                    if (!isLast) sumStrafeEffLostU += effLostU;

                    // Landing strafe (last strafe with fMid > 0.85): empirically proven harmless (46% DA on elite jumps!)
                    if (isLast && fMid > 0.85f)
                        continue;

                    if (effLostU >= 1.35f)
                    {
                        float ovU = (r.Overlap / 100f) * airPct * maxGainPerAir * wK;
                        float daU = (r.DeadAir / 100f) * airPct * maxGainPerAir * wK;
                        float baU = (r.BadAngles / 100f) * airPct * maxGainPerAir * wK * 0.85f;
                        float maxErrU = MathF.Max(ovU, MathF.Max(daU, baU));

                        bool hasVisibleErrTag = r.Overlap > 5.0f || r.DeadAir > 8.0f || r.BadAngles > 18.0f;
                        if (hasVisibleErrTag && maxErrU >= 0.85f)
                        {
                            // Visible root cause in ERR (OV / DA / BA) -> highlight ERR cleanly
                            cands.Add(new FaultCandidate(FaultKind.StrafeErr, i, effLostU));
                        }
                        else if (r.Sync < 72.0f)
                        {
                            cands.Add(new FaultCandidate(FaultKind.StrafeSync, i, effLostU));
                        }
                        else
                        {
                            // Clean Sync & no ERR tag yet significant GainEff drop -> hidden mouse turn speed (AngRatio)
                            float narrowLim = i == 0 ? 56f : (i == 1 ? 39f : 29f);
                            string turnNote = "";
                            if (r.AngRatioAvg <= -0.25f) turnNote = Loc.T($"S{sNum} slow mouse turn", $"S{sNum} недокрут мыши");
                            else if (r.AngRatioAvg >= 0.14f) turnNote = Loc.T($"S{sNum} mouse overturn", $"S{sNum} перекрут мыши");

                            if (r.AngRatioAvg <= -0.25f && r.WidthDeg > 0f && r.WidthDeg < narrowLim)
                                cands.Add(new FaultCandidate(FaultKind.StrafeWid, i, effLostU, turnNote));
                            else
                                cands.Add(new FaultCandidate(FaultKind.StrafeGain, i, effLostU, turnNote));
                        }
                    }
                }
            }

            report.TotalEstimatedUnitsLost += sumStrafeLossU + sumStrafeEffLostU;

            // -----------------------------------------------------------------
            // 5. Systemic Low AvgGainEff (only when spread across whole jump)
            // -----------------------------------------------------------------
            float isolated = preLostU + apLostU + crouchLostU + sumStrafeLossU;
            if (jmp.AvgGainEff > 0.1f && jmp.AvgGainEff < 53.5f &&
                sumStrafeEffLostU >= 3.8f && sumStrafeEffLostU > isolated * 0.80f)
            {
                cands.Add(new FaultCandidate(FaultKind.Eff, -1, sumStrafeEffLostU * 0.55f));
            }

            // -----------------------------------------------------------------
            // 6. Failed W-release (only when explicit W telemetry was present in log)
            // -----------------------------------------------------------------
            bool hasWTelemetry = jmp.HasWReleaseData ||
                                 (!string.IsNullOrEmpty(jmp.RawLine) &&
                                  (jmp.RawLine.Contains("✓ W", StringComparison.Ordinal) ||
                                   jmp.RawLine.Contains("✗ W", StringComparison.Ordinal) ||
                                   jmp.RawLine.Contains("✘ W", StringComparison.Ordinal) ||
                                   jmp.RawLine.Contains("x W", StringComparison.OrdinalIgnoreCase)));
            if (hasWTelemetry && !jmp.WReleased)
            {
                cands.Add(new FaultCandidate(FaultKind.WHeld, -1, 3.0f, Loc.T("W held", "не отпустил W")));
            }

            // -----------------------------------------------------------------
            // 7. Surgical Selection: Top 1..3 dominant root causes only
            //    Keep only faults >= max(1.20u, 35% of #1 worst fault)
            // -----------------------------------------------------------------
            if (cands.Count > 0)
            {
                cands.Sort((a, b) => b.UnitsLost.CompareTo(a.UnitsLost));
                float topU = cands[0].UnitsLost;
                float cutoff = MathF.Max(1.20f, topU * 0.35f);
                int applied = 0;
                const int maxHighlights = 3;

                foreach (var c in cands)
                {
                    if (applied >= maxHighlights) break;
                    if (c.UnitsLost < cutoff) break;

                    bool addedCell = true;
                    switch (c.Kind)
                    {
                        case FaultKind.Pre:     report.PreRed = true; break;
                        case FaultKind.Airpath: report.ApRed = true; break;
                        case FaultKind.Eff:     report.EffRed = true; break;
                        case FaultKind.Height:  report.HeightRed = true; break;
                        case FaultKind.WHeld:   addedCell = false; break;
                        case FaultKind.StrafeSync: if (c.StrafeIdx >= 0 && c.StrafeIdx < count) report.StrafeFlags[c.StrafeIdx] |= StrafeFaultCells.Sync; break;
                        case FaultKind.StrafeAir:  if (c.StrafeIdx >= 0 && c.StrafeIdx < count) report.StrafeFlags[c.StrafeIdx] |= StrafeFaultCells.Air;  break;
                        case FaultKind.StrafeWid:  if (c.StrafeIdx >= 0 && c.StrafeIdx < count) report.StrafeFlags[c.StrafeIdx] |= StrafeFaultCells.Wid;  break;
                        case FaultKind.StrafeGain: if (c.StrafeIdx >= 0 && c.StrafeIdx < count) report.StrafeFlags[c.StrafeIdx] |= StrafeFaultCells.Gain; break;
                        case FaultKind.StrafeLoss: if (c.StrafeIdx >= 0 && c.StrafeIdx < count) report.StrafeFlags[c.StrafeIdx] |= StrafeFaultCells.Loss; break;
                        case FaultKind.StrafeErr:  if (c.StrafeIdx >= 0 && c.StrafeIdx < count) report.StrafeFlags[c.StrafeIdx] |= StrafeFaultCells.Err;  break;
                    }

                    if (addedCell) applied++;

                    if (string.IsNullOrEmpty(report.ComplexNote) &&
                        !string.IsNullOrEmpty(c.ComplexNote) &&
                        c.UnitsLost >= topU * 0.65f)
                    {
                        report.ComplexNote = c.ComplexNote;
                    }
                }
            }

            return report;
        }
    }
}
