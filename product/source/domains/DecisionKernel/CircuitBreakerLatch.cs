using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Apex.Domains.DecisionKernel
{
    // Persisted LATCH for the portfolio circuit breaker (plan v7 section 1.1 #1: "halts NEW entries
    // until manual review/reset"). EdgeLibrary.EvaluateCircuitBreaker is a pure, stateless drawdown
    // check -- useful as-is for a historical backtest simulation (there is no operator mid-backtest to
    // manually reset, so the backtest models the idealized instantaneous rule: halted exactly while
    // drawdown >= cap, un-halted the moment it recovers). The LIVE-facing commands need the stronger,
    // sticky semantics the operator actually asked for: once tripped, STAYS tripped (even if equity
    // partially recovers on its own) until an operator deletes/resets this state file. This wrapper
    // adds exactly that latch on top of the pure check.
    //
    // State lives at storage/risk_monitor/circuit_breaker_state.json -- deliberately NOT under
    // storage/paper_edgelib/ (the protected, live-accumulating funding-harvest paper-track ledger) so
    // this can never collide with or be mistaken for that data.
    public sealed class CircuitBreakerLatchState
    {
        public bool Tripped { get; set; }
        public string TrippedAtUtc { get; set; }
        public decimal TrippedAtDrawdownPct { get; set; }
        public decimal HighWaterMarkUsd { get; set; }

        // TRUE when the state file EXISTS but could not be read or parsed. An absent file leaves this
        // false, because a genuinely new latch really does start empty. See Evaluate for why the
        // difference is worth a field: an unreadable latch that is treated as empty does not just
        // forget that the breaker tripped, it forgets the HIGH-WATER MARK, and the caller then writes
        // today's equity back as the new peak.
        public bool LoadFailed { get; set; }
    }

    public static class CircuitBreakerLatch
    {
        // Loads any prior latch state, re-evaluates the instantaneous drawdown, and LATCHES: the result
        // is Halted=true if either the check trips right now OR the latch was already tripped before.
        // On the first trip the state file is created/updated; an already-tripped latch is never
        // auto-cleared by a subsequently healthy reading -- only by deleting/resetting this file.
        //
        // FIXED 2026-07-18: this used to persist HighWaterMarkUsd ONLY on the instant of a first trip,
        // never on a normal (non-tripping) tick. That meant any caller relying on this method itself to
        // accumulate a running high-water-mark across calls (rather than computing its own HWM from an
        // external equity curve and passing it in as highWaterMarkSoFar every time) silently never saw
        // its peak grow -- e.g. FastLoopOrchestrator.MultiEdgePoolRuntime.cs's live decision cycle passed
        // the CURRENT tick's equity as highWaterMarkSoFar every single call, so hwm == currentEquity ==
        // 0% drawdown forever, and the breaker could never trip from its own perspective. Now ALWAYS
        // persists the latest max(highWaterMarkSoFar, prior) every call, tripped or not, so a caller that
        // has no external equity-curve file of its own can rely on this method's own persistence to build
        // an honest running peak over time.
        public static EdgeLibrary.CircuitBreakerResult Evaluate(string statePath, decimal currentEquity, decimal highWaterMarkSoFar, EdgeLibrary.CircuitBreakerConfig cfg)
        {
            // Cross-process lock (added 2026-07-18, sixth-round audit): three distinct operator.exe
            // commands (the scheduled edgelib-paper-track, and the manual edgelib-executor-dryrun /
            // edgelib-risk-monitor) all Load-modify-Save the SAME literal state file with no
            // synchronization. If two processes' calls interleave (e.g. an operator runs a manual
            // diagnostic at the exact moment the scheduled task fires), both Load() the same prior
            // state, compute independently, and the second Save() overwrites the first -- a process that
            // read a stale prior.Tripped=false can silently un-trip a breaker the other process just
            // tripped, since Tripped is computed from each caller's own now-stale snapshot, not
            // re-checked against what's actually on disk at Save time. A named, cross-process Mutex
            // (Windows global kernel object, not an in-process `lock`, which would not help here) keyed
            // off a hash of the state path serializes the whole Load-compute-Save sequence per file, so
            // two callers targeting DIFFERENT state files (e.g. this shared path vs the live
            // orchestrator's own circuit_breaker_state_live_edgelib.json) never contend on the same
            // mutex.
            using (var mutex = new Mutex(false, "Global\\APEX_CircuitBreakerLatch_" + HashPath(statePath)))
            {
                bool acquired = false;
                try
                {
                    // 5s timeout, not indefinite: a stuck/crashed holder must never permanently wedge every
                    // future circuit-breaker check (which would itself become an unintended, undetectable
                    // "always halted" or "always armed" state depending on the timeout's fallback below).
                    acquired = mutex.WaitOne(TimeSpan.FromSeconds(5));

                    var prior = Load(statePath);

                    // NEVER OVERWRITE A LATCH WE COULD NOT READ (2026-08-08).
                    //
                    // The live caller passes the CURRENT equity as highWaterMarkSoFar and relies on
                    // this method's persistence to remember the real peak. So when Load falls through
                    // to an empty state, `Math.Max(equity, 0)` is the current equity -- and the Save
                    // below then writes it back as the new high-water mark. The peak silently
                    // collapses to today's balance, and with it the halt level.
                    //
                    // Observed live: the mainnet latch went from a 311.52 peak to 287.10, which moved
                    // the halt from 200.97 to 218.06 -- the account gained $17 of rope with nothing
                    // reporting it. A high-water mark that DECREASES is impossible by definition, so
                    // there was no honest state in which that write was correct.
                    //
                    // The failure counter for this was added on 2026-08-06 and the BEHAVIOUR was left
                    // unchanged: it counted the problem without preventing it. Absent still means a
                    // legitimate fresh latch; unreadable now means do not write.
                    if (prior.LoadFailed)
                    {
                        var blind = EdgeLibrary.EvaluateCircuitBreaker(currentEquity, highWaterMarkSoFar, cfg);
                        return new EdgeLibrary.CircuitBreakerResult
                        {
                            Halted = cfg != null && cfg.Enabled && blind.Halted,
                            DrawdownPct = blind.DrawdownPct,
                            HighWaterMark = blind.HighWaterMark
                        };
                    }

                    decimal hwm = Math.Max(highWaterMarkSoFar, prior.HighWaterMarkUsd);
                    var instant = EdgeLibrary.EvaluateCircuitBreaker(currentEquity, hwm, cfg);
                    bool enabled = cfg != null && cfg.Enabled;
                    bool halted = enabled && (prior.Tripped || instant.Halted);
                    bool newlyTripped = enabled && instant.Halted && !prior.Tripped;

                    if (enabled)
                    {
                        Save(statePath, new CircuitBreakerLatchState
                        {
                            Tripped = prior.Tripped || instant.Halted,
                            TrippedAtUtc = newlyTripped ? DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) : prior.TrippedAtUtc,
                            TrippedAtDrawdownPct = newlyTripped ? instant.DrawdownPct : prior.TrippedAtDrawdownPct,
                            HighWaterMarkUsd = hwm
                        });
                    }

                    return new EdgeLibrary.CircuitBreakerResult { Halted = halted, DrawdownPct = instant.DrawdownPct, HighWaterMark = instant.HighWaterMark };
                }
                finally
                {
                    if (acquired)
                    {
                        try { mutex.ReleaseMutex(); } catch { }
                    }
                }
            }
        }

        private static string HashPath(string path)
        {
            using (var sha = SHA1.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes((path ?? string.Empty).ToUpperInvariant()));
                var sb = new StringBuilder();
                foreach (byte b in bytes) sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }

        // THE PEAK JOURNAL -- an append-only anchor OUTSIDE the state file (added 2026-08-14).
        //
        // The 2026-08-08 fix closed the UNREADABLE case and deliberately left ABSENT alone, because a
        // genuinely new latch really does start empty. That is true exactly once, on the first run of a
        // fresh account. For an account already trading, an absent latch is not a fresh start -- it is a
        // deleted one, and the two are indistinguishable from the file alone: Load returns an empty
        // state, the caller passes today's equity as highWaterMarkSoFar, and max(equity, 0) writes the
        // current balance back as the peak. Same collapse as the unreadable case, through the one door
        // the fix left open.
        //
        // Found by comparing the live latch against git: the mainnet peak read 293.81 while the seeded
        // value was 311.52 -- $12.39 of extra rope on the halt level, with the code that computes it
        // taking Math.Max and therefore incapable of lowering it. Only a lost file explains that.
        //
        // The journal is the external thing to compare against. It is append-only, written ONLY when the
        // peak actually rises or the breaker trips (so it grows a handful of lines a month), and both it
        // and the state file must be lost before a peak can collapse. A torn final line is safe by
        // construction: recovery takes the MAXIMUM over parseable lines, and a truncated number is
        // always smaller than the value it was truncated from.
        private const string PeakJournalSuffix = ".peaks.jsonl";

        private static readonly object s_journalLock = new object();
        private static readonly Dictionary<string, decimal> s_journalPeak = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, bool> s_journalTripped = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        private sealed class PeakJournalRecord
        {
            public decimal PeakUsd;
            public bool Tripped;
            public string TrippedAtUtc;
        }

        public static string PeakJournalPath(string statePath)
        {
            return (statePath ?? string.Empty) + PeakJournalSuffix;
        }

        // journalFailed distinguishes "no journal" (a real fresh start) from "a journal we could not
        // read" -- the same distinction the state file itself needed, for the same reason.
        private static PeakJournalRecord ReadPeakJournal(string statePath, out bool journalFailed)
        {
            journalFailed = false;
            var rec = new PeakJournalRecord { PeakUsd = 0m, Tripped = false, TrippedAtUtc = string.Empty };
            string jp = PeakJournalPath(statePath);
            try
            {
                if (!File.Exists(jp)) return rec;
                string[] lines = File.ReadAllLines(jp);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (string.IsNullOrEmpty(line)) continue;
                    decimal peak = Num(line, "peakUsd", 0m);
                    if (peak > rec.PeakUsd) rec.PeakUsd = peak;
                    if (Regex.IsMatch(line, "\"tripped\"\\s*:\\s*true", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                    {
                        rec.Tripped = true;
                        string at = Str(line, "utc");
                        if (!string.IsNullOrEmpty(at)) rec.TrippedAtUtc = at;
                    }
                }
            }
            catch (Exception ex)
            {
                journalFailed = true;
                Interlocked.Increment(ref s_loadFailures);
                s_lastError = "PeakJournal: " + ex.GetType().Name + ": " + ex.Message;
            }
            return rec;
        }

        // Appends only on a genuinely new peak or a first trip. The per-path cache exists so the live
        // decision cycle -- which calls Evaluate every few seconds -- does not re-read the journal on
        // every tick; it is seeded from disk once per process, so a restart still sees the true history.
        private static void AppendPeakJournal(string statePath, CircuitBreakerLatchState st)
        {
            if (st == null || st.HighWaterMarkUsd <= 0m) return;
            lock (s_journalLock)
            {
                decimal knownPeak;
                bool knownTrip;
                if (!s_journalPeak.TryGetValue(statePath, out knownPeak))
                {
                    bool failed;
                    var prior = ReadPeakJournal(statePath, out failed);
                    // A journal we could not read must not be treated as an empty one and appended over
                    // as if this were its first entry -- that would hand the recovery path a peak lower
                    // than the truth, which is the whole defect this mechanism exists to prevent.
                    if (failed) return;
                    knownPeak = prior.PeakUsd;
                    knownTrip = prior.Tripped;
                    s_journalPeak[statePath] = knownPeak;
                    s_journalTripped[statePath] = knownTrip;
                }
                else
                {
                    s_journalTripped.TryGetValue(statePath, out knownTrip);
                }

                bool peakRose = st.HighWaterMarkUsd > knownPeak;
                bool firstTrip = st.Tripped && !knownTrip;
                if (!peakRose && !firstTrip) return;

                string line = string.Format(CultureInfo.InvariantCulture,
                    "{{\"utc\":\"{0}\",\"peakUsd\":{1:F2},\"tripped\":{2}}}",
                    DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                    st.HighWaterMarkUsd,
                    st.Tripped ? "true" : "false");
                File.AppendAllText(PeakJournalPath(statePath), line + Environment.NewLine);

                s_journalPeak[statePath] = Math.Max(knownPeak, st.HighWaterMarkUsd);
                s_journalTripped[statePath] = knownTrip || st.Tripped;
            }
        }

        public static CircuitBreakerLatchState Load(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    decimal hwm = Num(json, "highWaterMarkUsd", 0m);
                    return new CircuitBreakerLatchState
                    {
                        Tripped = Regex.IsMatch(json, "\"tripped\"\\s*:\\s*true", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
                        TrippedAtUtc = Str(json, "trippedAtUtc"),
                        TrippedAtDrawdownPct = Num(json, "trippedAtDrawdownPct", 0m),
                        HighWaterMarkUsd = hwm,
                        // A FILE THAT EXISTS AND YIELDS NO PEAK IS DAMAGED, NOT FRESH.
                        //
                        // This is the likelier real-world corruption than an exception: a truncated or
                        // partially-written file still parses, `Num` returns its 0 default, and the
                        // caller -- which passes current equity as highWaterMarkSoFar -- then saves
                        // today's balance back as the new peak. No exception is thrown, so a
                        // failure counter guarding only the catch block never sees it.
                        //
                        // Once written, a legitimate latch always carries a positive peak. Zero on an
                        // existing file therefore means the content is not trustworthy, and the only
                        // safe response is to refuse to overwrite it.
                        LoadFailed = hwm <= 0m
                    };
                }
            }
            catch (Exception ex)
            {
                // A corrupt or unreadable latch file falls through to a DEFAULT state, whose Tripped is
                // false. That default is not neutral -- it means "the breaker never fired", which is the
                // permissive answer, and it is reached by the same path whether the file is genuinely
                // absent (correct) or unreadable (dangerous). Those two must not be indistinguishable on
                // the one mechanism that stops the account bleeding, so the unreadable case is counted
                // and its error kept. See WriteAtomic's comment for how a truncated file gets here.
                Interlocked.Increment(ref s_loadFailures);
                s_lastError = "Load: " + ex.GetType().Name + ": " + ex.Message;
                return new CircuitBreakerLatchState { LoadFailed = true };
            }

            // THE FILE IS ABSENT. That is a fresh latch only if nothing was ever recorded for it.
            bool journalFailed;
            var journal = ReadPeakJournal(path, out journalFailed);
            if (journalFailed)
            {
                // Same rule as an unreadable state file: refuse to write rather than write a peak we
                // cannot justify. LoadFailed makes Evaluate return without persisting.
                return new CircuitBreakerLatchState { LoadFailed = true };
            }
            if (journal.PeakUsd > 0m)
            {
                // The state file was lost, not never-created. Recover the peak, and the trip with it --
                // a latch that forgets it tripped resumes trading on a restart, which is the failure the
                // sticky semantics exist to prevent. Evaluate re-persists this, so the file self-heals.
                return new CircuitBreakerLatchState
                {
                    Tripped = journal.Tripped,
                    TrippedAtUtc = journal.TrippedAtUtc ?? string.Empty,
                    TrippedAtDrawdownPct = 0m,
                    HighWaterMarkUsd = journal.PeakUsd,
                    LoadFailed = false
                };
            }
            return new CircuitBreakerLatchState();
        }

        public static void Save(string path, CircuitBreakerLatchState st)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var sb = new StringBuilder();
                sb.AppendLine("{");
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "  \"tripped\": {0}, \"trippedAtUtc\": \"{1}\", \"trippedAtDrawdownPct\": {2:F2}, \"highWaterMarkUsd\": {3:F2}",
                    st.Tripped ? "true" : "false", st.TrippedAtUtc, st.TrippedAtDrawdownPct, st.HighWaterMarkUsd));
                sb.AppendLine("}");
                WriteAtomic(path, sb.ToString());

                // Inside the same try on purpose: if the redundant anchor fails to write, the redundancy
                // does not exist, and that must be counted rather than assumed. The state file is already
                // safely on disk at this point, so this can only ever add information about a failure.
                AppendPeakJournal(path, st);
            }
            catch (Exception ex)
            {
                // WriteAtomic deliberately rethrows so a partial write can never be mistaken for a
                // successful one -- and this caller then swallowed it, which threw that guarantee away.
                // A failed save means the latch in memory says TRIPPED while the file on disk still says
                // otherwise, and the next restart reads the file. That is how a real halt silently
                // becomes a resumed one. Counted and retained; never thrown, because failing to persist
                // the breaker must not also crash the loop that enforces it in memory.
                Interlocked.Increment(ref s_saveFailures);
                s_lastError = "Save: " + ex.GetType().Name + ": " + ex.Message;
            }
        }

        // ── The GATE, extracted so it can be tested by behaviour instead of by grep ────────────────
        //
        // This logic used to live inline in FastLoopOrchestrator's decision cycle, which made it
        // unreachable from a test. What "covered" it was a test that read Program.cs and
        // FastLoopOrchestrator*.cs as TEXT and asserted that the strings "Halted" and
        // "new List<EdgeDecision>()" appeared within 200 characters of each other. That test breaks
        // on a rename and passes on a logic change that keeps the strings -- it verified the SHAPE of
        // the source, never the behaviour. 85 tests of that exact family were deleted on 2026-08-06
        // for claiming to check things they did not touch; this was another one, guarding the single
        // mechanism that stops the account bleeding at 15% drawdown.
        //
        // Pure by construction: no I/O, no clock, no state. Given "did the breaker trip", it returns
        // exactly what the caller must publish. A test can now assert that a tripped breaker really
        // does empty the decision list, rather than that the source code looks like it would.
        public sealed class GateOutcome
        {
            public bool EntriesHalted { get; set; }
            public int RoutedDecisionCount { get; set; }
            public string Blocker { get; set; }
            public List<EdgeDecision> Decisions { get; set; }
        }

        public const string TrippedBlocker = "CIRCUIT_BREAKER_TRIPPED";

        public static GateOutcome ApplyGate(bool halted, List<EdgeDecision> decisions)
        {
            var safe = decisions ?? new List<EdgeDecision>();
            if (halted)
            {
                // A logged-but-unenforced trip is worse than no breaker, because it looks safe.
                return new GateOutcome
                {
                    EntriesHalted = true,
                    RoutedDecisionCount = 0,
                    Blocker = TrippedBlocker,
                    Decisions = new List<EdgeDecision>()
                };
            }
            return new GateOutcome
            {
                EntriesHalted = false,
                RoutedDecisionCount = safe.Count,
                Blocker = null,
                Decisions = safe
            };
        }

        private static int s_saveFailures;
        private static int s_loadFailures;
        private static string s_lastError;

        // Persistence failures on the latch since process start. Non-zero means the on-disk breaker
        // state may disagree with the in-memory one, so a restart could resume trading after a halt.
        public static int SaveFailures { get { return s_saveFailures; } }

        public static int LoadFailures { get { return s_loadFailures; } }

        public static string LastError { get { return s_lastError ?? string.Empty; } }

        // Atomic write: content lands fully-formed at `path` or not at all, never truncated mid-write.
        // A plain File.WriteAllText(path, ...) truncates the existing file in place before writing the new
        // content -- a Stop-Service -Force (every deploy does this) landing mid-write leaves a truncated,
        // unparseable state file that Load()'s catch-all silently treats as "never tripped" and resets the
        // latch, quietly discarding a real trip (or a real high-water-mark) this latch exists specifically
        // to remember. Writing to a uniquely-named temp file first and then swapping it into place
        // (File.Replace when the destination already exists -- a single atomic OS call on the same volume
        // -- or File.Move for the very first write) means a crash during the write only ever leaves a
        // stray .tmp file behind; the real path is untouched until the swap, which itself cannot produce a
        // partial file. Errors are swallowed by the caller's own try/catch, matching this method's
        // pre-existing behavior (Load()'s error handling is intentionally unchanged).
        private static void WriteAtomic(string path, string content)
        {
            string tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tempPath, content);
                if (File.Exists(path))
                {
                    File.Replace(tempPath, path, null);
                }
                else
                {
                    File.Move(tempPath, path);
                }
            }
            catch
            {
                try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
                throw;
            }
        }

        private static decimal Num(string s, string f, decimal d)
        {
            var m = Regex.Match(s, "\"" + Regex.Escape(f) + "\"\\s*:\\s*(-?\\d+(?:\\.\\d+)?)", RegexOptions.CultureInvariant);
            decimal v;
            return m.Success && decimal.TryParse(m.Groups[1].Value, NumberStyles.Any, CultureInfo.InvariantCulture, out v) ? v : d;
        }

        private static string Str(string s, string f)
        {
            var m = Regex.Match(s, "\"" + Regex.Escape(f) + "\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.CultureInvariant);
            return m.Success ? m.Groups[1].Value : string.Empty;
        }
    }
}
