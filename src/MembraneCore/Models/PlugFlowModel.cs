using System;
using MembraneCore.Solvers;

namespace MembraneCore.Models
{
    /// <summary>
    /// Shindo-type 1D plug-flow permeation models for CO- and COUNTER-current arrangements. Unlike cross-flow, the
    /// permeate flows alongside the membrane, so the local flux is driven by the <em>bulk permeate-stream</em>
    /// partial pressure: <c>J_i = S_i (x_i P_r − y_i P_p)</c> with y_i the flowing-permeate composition at that point.
    /// </summary>
    /// <remarks>
    /// Both patterns march the component balances with an implicit midpoint rule in the permeate composition, so the
    /// closed end, where the permeate flow is zero and y is the local flux fraction, needs no special start-up and
    /// pressure ratios close to one stay stable. Every step is one scalar equation solved by a monotone Newton iteration.
    /// <list type="bullet">
    /// <item><b>Co-current:</b> an initial-value problem in area, marched from the feed end.</item>
    /// <item><b>Counter-current:</b> a boundary-value problem solved by <see cref="CounterCurrentSolver"/>. It throws if
    /// the feed is not reproduced; an unconverged result is never returned.</item>
    /// </list>
    /// Isothermal, constant permeance, no back-permeation (negative local fluxes are set to zero).
    /// </remarks>
    public static class PlugFlowModel
    {
        /// <summary>Default number of marching steps along the module.</summary>
        public const int DefaultCells = 400;
        private const double FullPermeation = 1e-6;      // retentate fraction below which the feed counts as exhausted

        /// <summary>Solve to a target overall stage cut (dimensionless; for design/validation).</summary>
        public static MembraneResult SolveByStageCut(double[] feed, double[] permeance, double gamma,
                                                     FlowPattern pattern, double stageCut, int cells = DefaultCells,
                                                     double[]? a = null, double[]? b = null)
        {
            if (stageCut <= 0.0 || stageCut >= 1.0) throw new ArgumentOutOfRangeException(nameof(stageCut));
            if (pattern == FlowPattern.CounterCurrent)
                return CounterResult(new CounterCurrentSolver(feed, permeance, gamma, cells, a, b).AtStageCut(stageCut), 1.0, 0);
            double lambda = RequiredLoading(feed, permeance, 1.0, gamma, pattern, stageCut, cells, a, b);
            return SolveCore(feed, permeance, 1.0, gamma, pattern, lambda, 1.0, cells, 0, a, b);
        }

        /// <summary>Solve given membrane area, absolute pressures and feed flow (the unit-op form).</summary>
        public static MembraneResult SolveByArea(double[] feed, double feedMolarFlow, double[] permeanceSI,
                                                 double retentatePressure, double permeatePressure,
                                                 FlowPattern pattern, double area, int cells = DefaultCells,
                                                 int profilePoints = 0, double[]? a = null, double[]? b = null)
        {
            CheckOperatingPoint(feedMolarFlow, retentatePressure, permeatePressure);
            if (area <= 0.0) throw new ArgumentOutOfRangeException(nameof(area));
            // Loading Λ = (max permeance)·P_r·area / feed flow: dimensionless, because SolveCore marches flows per unit feed.
            double lambda = Max(permeanceSI) * retentatePressure * area / feedMolarFlow;
            return SolveCore(feed, permeanceSI, retentatePressure, permeatePressure, pattern, lambda, feedMolarFlow, cells, profilePoints, a, b);
        }

        /// <summary>Membrane area that gives a target stage cut at the stated feed flow and pressures.</summary>
        public static double RequiredArea(double[] feed, double feedMolarFlow, double[] permeanceSI,
                                          double retentatePressure, double permeatePressure, FlowPattern pattern,
                                          double stageCut, int cells = DefaultCells, double[]? a = null, double[]? b = null)
        {
            CheckOperatingPoint(feedMolarFlow, retentatePressure, permeatePressure);
            if (stageCut <= 0.0 || stageCut >= 1.0) throw new ArgumentOutOfRangeException(nameof(stageCut));
            double lambda = RequiredLoading(feed, permeanceSI, retentatePressure, permeatePressure, pattern, stageCut, cells, a, b);
            return lambda * feedMolarFlow / (Max(permeanceSI) * retentatePressure);
        }

        private static void CheckOperatingPoint(double feedMolarFlow, double pr, double pp)
        {
            if (feedMolarFlow <= 0.0) throw new ArgumentOutOfRangeException(nameof(feedMolarFlow));
            if (pp >= pr) throw new InvalidOperationException("Permeate pressure must be below retentate pressure (γ < 1).");
        }

        private static double Max(double[] v) { double m = 0.0; foreach (var s in v) if (s > m) m = s; return m; }

        private static double RequiredLoading(double[] feed, double[] permeance, double pr, double pp, FlowPattern pattern,
                                              double stageCut, int cells, double[]? a, double[]? b)
        {
            if (pattern == FlowPattern.CounterCurrent)
                return new CounterCurrentSolver(feed, permeance, pp / pr, cells, a, b).AtStageCut(stageCut).Loading;

            double Cut(double l) => SolveCore(feed, permeance, pr, pp, pattern, l, 1.0, cells, 0, a, b).StageCut;
            double lo = 0.0, hi = 1.0;
            int guard = 0;
            while (Cut(hi) < stageCut)
            {
                lo = hi; hi *= 2.0;
                if (++guard > 60) throw new InvalidOperationException($"A stage cut of {stageCut} cannot be reached with these permeances and pressures.");
            }
            for (int it = 0; it < 200 && hi - lo > 1e-15 * hi; it++)
            {
                double mid = 0.5 * (lo + hi), th = Cut(mid);
                if (Math.Abs(th - stageCut) < 1e-10) return mid;
                if (th < stageCut) lo = mid; else hi = mid;
            }
            return 0.5 * (lo + hi);
        }

        /// <summary>
        /// Core solve. <paramref name="lambda"/> = S_m·P_r·Area/F is the dimensionless loading: over a loading step s the
        /// permeated amount per unit feed is β_i (a_i x_i − γ b_i y_i) s, with β_i = S_i/S_m.
        /// </summary>
        private static MembraneResult SolveCore(double[] feed, double[] permeance, double pr, double pp,
                                                FlowPattern pattern, double lambda, double feedFlow, int n,
                                                int profilePoints = 0, double[]? a = null, double[]? b = null)
        {
            var z = Normalize(feed);
            double gamma = pp / pr, sm = Max(permeance);
            if (sm <= 0.0) throw new InvalidOperationException("At least one component must have a positive permeance.");
            switch (pattern)
            {
                case FlowPattern.CoCurrent: return CoCurrent(z, permeance, sm, gamma, lambda, feedFlow, n, profilePoints, a, b);
                case FlowPattern.CounterCurrent:
                    return CounterResult(new CounterCurrentSolver(z, permeance, gamma, n, a, b).AtLoading(lambda), feedFlow, profilePoints);
                case FlowPattern.CrossFlow:
                    // Delegate to the dedicated cross-flow model for consistency with its validation.
                    return CrossFlowModel.SolveByArea(z, feedFlow, permeance, pr, pp, lambda * feedFlow / (sm * pr), 4000, profilePoints, a, b);
                default: throw new ArgumentOutOfRangeException(nameof(pattern));
            }
        }

        // ---- Co-current: forward march in area (IVP) ----
        private static MembraneResult CoCurrent(double[] z, double[] permeance, double sm, double gamma, double lambda,
                                                double feedFlow, int n, int profilePoints, double[]? a, double[]? b)
        {
            int nc = z.Length;
            var aa = Coeffs(a, nc); var bb = Coeffs(b, nc);
            var r = (double[])z.Clone();   // retentate component flow (per unit feed)
            var v = new double[nc];        // permeate component flow accumulated (per unit feed)
            var flux = new double[nc]; var G = new double[nc]; var K = new double[nc];
            var prof = MakeProfile(profilePoints, nc, n, out int[]? sampleAt);
            int sIdx = 0;
            double R = 1.0;
            double Step(double s, double flow) => CoStep(r, v, flow, permeance, sm, gamma, aa, bb, s, flux, G, K);

            for (int c = 0; c < n; c++)
            {
                if (prof != null && sIdx < prof.Points && sampleAt![sIdx] == c)
                {
                    var x = Fractions(r, nc);
                    double V = Sum(v);
                    var y = V > 0.0 ? Fractions(v, nc) : LocalPermeateSolver.Solve(x, permeance, gamma, a, b);
                    while (sIdx < prof.Points && sampleAt[sIdx] == c) { CrossFlowModel.RecordSample(prof, sIdx, (double)c / (n - 1), z, x, y, V); sIdx++; }
                }
                double left = lambda / n;
                while (left > 0.0 && R > 0.0)
                {
                    // At most a fifth of the retentate per step, so that the exhausted end is resolved.
                    double s = left, total = Step(s, R);
                    while (total > 0.2 * R) { s *= 0.5; total = Step(s, R); }
                    if (total <= 0.0) break;             // no driving force left
                    Step(s, R - 0.5 * total);            // repeat with the retentate flow at mid-step
                    for (int i = 0; i < nc; i++) { r[i] -= flux[i]; v[i] += flux[i]; }
                    R = Sum(r); left -= s;
                    if (R <= FullPermeation) { for (int i = 0; i < nc; i++) { v[i] = z[i]; r[i] = 0.0; } R = 0.0; }
                }
            }
            var result = Assemble(z, r, feedFlow, n, 0.0);
            result.Profile = prof;
            return result;
        }

        /// <summary>
        /// Amounts permeating over a loading step s at retentate flow R: each component decays exponentially towards
        /// equilibrium with the mid-step permeate, flux_i = E_i (r_i − γ b_i y_i R / a_i), E_i = 1 − exp(−β_i a_i s / R),
        /// so it can neither overshoot nor go negative. Returns the total.
        /// </summary>
        private static double CoStep(double[] r, double[] v, double R, double[] S, double sm, double gamma,
                                     double[] a, double[] b, double s, double[] flux, double[] G, double[] K)
        {
            int nc = r.Length;
            double v0 = Sum(v), V = v0, gSum = 0.0;
            for (int i = 0; i < nc; i++)
            {
                double beta = S[i] > 0.0 ? S[i] / sm : 0.0, k = beta * a[i] * s / R;
                double e = k < 1e-5 ? k * (1.0 - 0.5 * k) : 1.0 - Math.Exp(-k);
                G[i] = 0.5 * e * r[i]; K[i] = 0.5 * e * gamma * b[i] * R / a[i];
                gSum += G[i];
            }
            if (gSum <= 0.0) { Array.Clear(flux, 0, nc); return 0.0; }
            // Mid-step permeate flow V from Σ y_i(V) = 1 with y_i = max(v_i/V, (v_i+G_i)/(V+K_i)): convex and decreasing
            // in V, so Newton from below converges monotonically.
            if (gamma <= 0.0) V = v0 + gSum;
            else
                for (int it = 0; it < 200; it++)
                {
                    double h = -1.0, dh = 0.0;
                    for (int i = 0; i < nc; i++)
                    {
                        bool on = V * G[i] > K[i] * v[i] || (V <= 0.0 && G[i] > 0.0);
                        double num = on ? v[i] + G[i] : v[i], den = on ? V + K[i] : V;
                        if (num <= 0.0) continue;
                        h += num / den; dh -= num / (den * den);
                    }
                    if (h <= 1e-14) break;
                    double step = -h / dh;
                    V += step;
                    if (step <= 1e-15 * V) break;
                }
            if (V <= 0.0) { Array.Clear(flux, 0, nc); return 0.0; }
            double total = 0.0;
            for (int i = 0; i < nc; i++)
            {
                double f = 2.0 * (V * G[i] - K[i] * v[i]) / (V + K[i]);
                flux[i] = f > 0.0 ? Math.Min(f, r[i]) : 0.0; total += flux[i];
            }
            return total;
        }

        // ---- Counter-current ----
        private static MembraneResult CounterResult(CounterCurrentSolver.Solution s, double feedFlow, int profilePoints)
        {
            int nc = s.Feed.Length;
            var rOut = new double[nc];
            for (int i = 0; i < nc; i++) rOut[i] = (1.0 - s.StageCut) * s.Outlet[i];
            var result = Assemble(s.Feed, rOut, feedFlow, s.Steps, s.FeedResidual);
            if (profilePoints > 1) result.Profile = s.Profile(profilePoints);
            return result;
        }

        /// <summary>Allocates a profile and its cell-sample indices (0..n-1), or null if not requested.</summary>
        private static MembraneProfile? MakeProfile(int profilePoints, int nc, int n, out int[]? sampleAt)
        {
            sampleAt = null;
            if (profilePoints <= 1) return null;
            var prof = new MembraneProfile(profilePoints, nc);
            sampleAt = new int[profilePoints];
            for (int k = 0; k < profilePoints; k++)
                sampleAt[k] = (int)Math.Round((double)k * (n - 1) / (profilePoints - 1));
            return prof;
        }

        // ---- shared helpers ----
        internal static double Sum(double[] v) { double s = 0.0; for (int i = 0; i < v.Length; i++) s += v[i]; return s; }

        // Per-component fugacity coefficients with default 1 (ideal gas) when the array is absent/mismatched.
        internal static double[] Coeffs(double[]? c, int nc)
        {
            var r = new double[nc];
            for (int i = 0; i < nc; i++) r[i] = (c != null && c.Length == nc && c[i] > 0.0) ? c[i] : 1.0;
            return r;
        }

        internal static double[] Fractions(double[] v, int nc)
        {
            double s = 0.0; for (int i = 0; i < nc; i++) s += v[i] > 0.0 ? v[i] : 0.0;
            var f = new double[nc];
            if (s <= 0.0) return f;
            for (int i = 0; i < nc; i++) f[i] = (v[i] > 0.0 ? v[i] : 0.0) / s;
            return f;
        }

        internal static double[] Normalize(double[] v)
        {
            int nc = v.Length; var z = new double[nc]; double s = 0.0;
            for (int i = 0; i < nc; i++) { z[i] = v[i] > 0.0 ? v[i] : 0.0; s += z[i]; }
            if (s <= 0.0) throw new ArgumentException("Composition sums to zero.");
            for (int i = 0; i < nc; i++) z[i] /= s;
            return z;
        }

        private static MembraneResult Assemble(double[] z, double[] rOut, double feedFlow, int cells, double residual)
        {
            int nc = z.Length;
            double rtot = 0.0; for (int i = 0; i < nc; i++) rtot += rOut[i];
            var xret = new double[nc];
            for (int i = 0; i < nc; i++) xret[i] = rtot > 0.0 ? rOut[i] / rtot : 0.0;

            var p = new double[nc]; double ptot = 0.0;
            for (int i = 0; i < nc; i++) { p[i] = z[i] - rOut[i]; if (p[i] < 0.0) p[i] = 0.0; ptot += p[i]; }
            var yperm = new double[nc];
            for (int i = 0; i < nc; i++) yperm[i] = ptot > 0.0 ? p[i] / ptot : 0.0;

            var recovery = new double[nc];
            for (int i = 0; i < nc; i++) recovery[i] = z[i] > 0.0 ? p[i] / z[i] : 0.0;

            double mb = residual;
            for (int i = 0; i < nc; i++) { double res = Math.Abs(z[i] - rOut[i] - p[i]); if (res > mb) mb = res; }

            return new MembraneResult(xret, yperm, ptot, recovery, rtot * feedFlow, ptot * feedFlow, cells, mb);
        }
    }
}
