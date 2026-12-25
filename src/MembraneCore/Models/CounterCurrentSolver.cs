using System;
using System.Collections.Generic;
using MembraneCore.Solvers;

namespace MembraneCore.Models
{
    /// <summary>
    /// Counter-current boundary-value problem in dimensionless form (flows per unit feed). For a given stage cut the
    /// balances are marched from the retentate outlet to the feed with the permeate flow as independent variable, which
    /// fixes both end flows. The unknown outlet composition is found by a damped Newton iteration that must reproduce
    /// the feed; a solve that does not converge throws. See <see cref="PlugFlowModel"/>.
    /// </summary>
    /// <remarks>
    /// Known limit: when practically all of the feed has permeated (stage cut above about 0.98) and the permeances span
    /// several orders of magnitude, the fast components' outlet traces fall below the floating-point range and the solve
    /// may report non-convergence.
    /// </remarks>
    internal sealed class CounterCurrentSolver
    {
        private const double FeedTolerance = 1e-10;     // on the logarithm of the feed composition ratios
        private const double MinRetentate = 1e-6;       // retentate fraction below which the feed counts as exhausted

        private readonly double[] _z, _beta, _a, _b, _permeance;
        private readonly double[]? _aIn, _bIn;
        private readonly double _gamma, _maxCut;
        private readonly int _n, _nc, _ref;

        internal CounterCurrentSolver(double[] feed, double[] permeance, double gamma, int steps, double[]? a, double[]? b)
        {
            if (gamma >= 1.0) throw new InvalidOperationException("Permeate pressure must be below retentate pressure (γ < 1).");
            _z = PlugFlowModel.Normalize(feed); _nc = _z.Length; _n = steps; _gamma = gamma;
            _permeance = permeance; _aIn = a; _bIn = b;
            _a = PlugFlowModel.Coeffs(a, _nc); _b = PlugFlowModel.Coeffs(b, _nc);
            double sm = 0.0; foreach (var s in permeance) if (s > sm) sm = s;
            if (sm <= 0.0) throw new InvalidOperationException("At least one component must have a positive permeance.");
            _beta = new double[_nc]; _ref = -1;
            double permeable = 0.0;
            for (int i = 0; i < _nc; i++)
            {
                _beta[i] = permeance[i] > 0.0 ? permeance[i] / sm : 0.0;
                if (_z[i] <= 0.0) continue;
                if (_beta[i] > 0.0) permeable += _z[i];
                if (_ref < 0 || _beta[i] < _beta[_ref]) _ref = i;      // least permeable component present
            }
            _maxCut = permeable * (1.0 - MinRetentate);
            // Nothing permeates from the feed composition if Σ a_i z_i / (γ b_i) over the permeating components is at most one,
            // which fugacity coefficients can cause at a high permeate pressure.
            double drive = 0.0;
            for (int i = 0; i < _nc; i++) if (_beta[i] > 0.0) drive += _a[i] * _z[i] / _b[i];
            if (drive <= gamma)
                throw new InvalidOperationException("No permeation: the permeate pressure leaves no driving force at the feed composition.");
        }

        /// <summary>A converged solution; node states run from the retentate outlet to the feed end.</summary>
        internal sealed class Solution
        {
            internal double[] Feed = null!, Outlet = null!;
            internal double StageCut, Loading, FeedResidual;
            internal int Steps;
            internal List<Node> Nodes = null!;

            internal MembraneProfile Profile(int points)
            {
                int nc = Feed.Length, j = Nodes.Count - 1;
                var prof = new MembraneProfile(points, nc);
                for (int k = 0; k < points; k++)
                {
                    double pos = (double)k / (points - 1), fromOutlet = (1.0 - pos) * Loading;
                    while (j > 1 && Nodes[j - 1].Loading >= fromOutlet) j--;
                    Node hi = Nodes[j], lo = Nodes[j - 1];
                    double w = hi.Loading > lo.Loading ? (fromOutlet - lo.Loading) / (hi.Loading - lo.Loading) : 0.0;
                    w = Math.Max(0.0, Math.Min(1.0, w));
                    var x = new double[nc]; var y = new double[nc];
                    for (int i = 0; i < nc; i++) { x[i] = lo.X[i] + w * (hi.X[i] - lo.X[i]); y[i] = lo.Y[i] + w * (hi.Y[i] - lo.Y[i]); }
                    CrossFlowModel.RecordSample(prof, k, pos, Feed, x, y, StageCut - (lo.Permeate + w * (hi.Permeate - lo.Permeate)));
                }
                return prof;
            }
        }

        internal struct Node
        {
            internal double Loading, Permeate;
            internal double[] X, Y;
        }

        // ---- solves ----

        internal Solution AtStageCut(double cut)
        {
            if (cut > _maxCut) throw new InvalidOperationException($"A stage cut of {cut} cannot be reached with these permeances.");
            return Build(cut, Close(cut, null) ?? throw NotConverged(cut));
        }

        internal Solution AtLoading(double loading)
        {
            // Loading rises monotonically with the stage cut: bracket upwards, then bracketed secant with bisection.
            double[]? w = null;
            double lo = 0.0, fLo = -loading, hi, fHi;
            var y0 = LocalPermeateSolver.Solve(_z, _permeance, _gamma, _aIn, _bIn);
            double j0 = 0.0;
            for (int i = 0; i < _nc; i++) j0 += Math.Max(0.0, _beta[i] * (_a[i] * _z[i] - _gamma * _b[i] * y0[i]));
            double trial = Math.Min(0.5 * _maxCut, Math.Max(1e-12, j0 * loading));
            while (true)
            {
                double f = LoadingAt(trial, ref w) - loading;
                if (f >= 0.0) { hi = trial; fHi = f; break; }
                if (trial >= _maxCut) return Build(_maxCut, w!);          // more area than full permeation needs
                lo = trial; fLo = f;
                trial = _maxCut - trial < 2.0 * MinRetentate ? _maxCut : 0.5 * (trial + _maxCut);
            }
            int side = 0;
            for (int it = 0; it < 200 && hi - lo > 1e-14; it++)
            {
                bool bisect = double.IsInfinity(fHi) || it % 4 == 3;
                double m = bisect ? 0.5 * (lo + hi) : (lo * fHi - hi * fLo) / (fHi - fLo);
                if (!(m > lo && m < hi)) m = 0.5 * (lo + hi);
                double f = LoadingAt(m, ref w) - loading;
                if (Math.Abs(f) <= 1e-11 * loading) { lo = hi = m; break; }
                if (f < 0.0) { lo = m; fLo = f; if (side == -1) fHi *= 0.5; side = -1; }
                else { hi = m; fHi = f; if (side == 1) fLo *= 0.5; side = 1; }
            }
            double cut = lo > 0.0 ? lo : hi;
            var solution = Build(cut, Close(cut, w) ?? throw NotConverged(cut));
            // A stage cut without a solution counted as "too high" above; accept only a root that reproduces the area.
            if (Math.Abs(solution.Loading - loading) > 1e-6 * loading) throw NotConverged(cut);
            return solution;
        }

        private double LoadingAt(double cut, ref double[]? w)
        {
            var next = Close(cut, w);
            if (next == null) return double.PositiveInfinity;   // the driving force can vanish before the feed is exhausted
            w = next;
            return March(cut, Composition(next), null, null);
        }

        private static InvalidOperationException NotConverged(double cut) =>
            new InvalidOperationException($"The counter-current solve did not converge at stage cut {cut:G6}.");

        private Solution Build(double cut, double[] w)
        {
            var x = Composition(w); var feed = new double[_nc];
            var nodes = new List<Node>(_n + 1);
            double loading = March(cut, x, feed, nodes), res = 0.0;
            for (int i = 0; i < _nc; i++) res = Math.Max(res, Math.Abs(feed[i] - _z[i]));
            return new Solution { Feed = _z, Outlet = x, StageCut = cut, Loading = loading, FeedResidual = res, Steps = _n, Nodes = nodes };
        }

        // ---- outlet composition: Newton on ln(x_i/x_ref) so that the march reproduces the feed ----

        private double[] Composition(double[] w)
        {
            double top = double.NegativeInfinity, s = 0.0;
            for (int i = 0; i < _nc; i++) if (_z[i] > 0.0 && w[i] > top) top = w[i];
            var x = new double[_nc];
            for (int i = 0; i < _nc; i++) if (_z[i] > 0.0) { x[i] = Math.Exp(Math.Max(w[i] - top, -600.0)); s += x[i]; }
            for (int i = 0; i < _nc; i++) x[i] /= s;
            return x;
        }

        private double[]? Residual(double cut, double[] w)
        {
            var feed = new double[_nc];
            if (double.IsInfinity(March(cut, Composition(w), feed, null))) return null;
            var g = new double[_nc];
            for (int i = 0; i < _nc; i++)
                if (_z[i] > 0.0 && i != _ref) g[i] = Math.Log(feed[i] / feed[_ref] * (_z[_ref] / _z[i]));
            return g;
        }

        private static double Norm(double[] g)
        {
            double m = 0.0;
            foreach (var v in g) { if (double.IsNaN(v)) return double.PositiveInfinity; m = Math.Max(m, Math.Abs(v)); }
            return m;
        }

        /// <summary>Outlet composition (as log ratios) that reproduces the feed at this stage cut, or null.</summary>
        private double[]? Close(double cut, double[]? guess)
        {
            if (guess != null) { var w = Newton(cut, guess); if (w != null) return w; }
            var start = TryCrossFlowOutlet(cut);
            if (start != null) { var w = Newton(cut, start); if (w != null) return w; }
            // Continuation in the stage cut from the feed composition.
            double done = 0.0, step = cut / 8.0; var last = LogRatios(_z);
            while (done < cut)
            {
                double next = Math.Min(cut, done + step);
                var w = Newton(next, last);
                if (w != null) { last = w; done = next; step *= 1.5; }
                else if ((step *= 0.5) < 0.01 * cut) return null;
            }
            return last;
        }

        private double[]? Newton(double cut, double[] start)
        {
            var w = (double[])start.Clone();
            var g = Residual(cut, w); if (g == null) return null;
            double norm = Norm(g);
            var idx = new List<int>(); for (int i = 0; i < _nc; i++) if (_z[i] > 0.0 && i != _ref) idx.Add(i);
            int m = idx.Count;
            for (int it = 0; it < 40; it++)
            {
                if (norm <= FeedTolerance) return w;
                var jac = new double[m, m + 1];
                for (int c = 0; c < m; c++)
                {
                    const double h = 1e-6;
                    var wp = (double[])w.Clone(); wp[idx[c]] += h;
                    var gp = Residual(cut, wp); if (gp == null) return null;
                    for (int r = 0; r < m; r++) jac[r, c] = (gp[idx[r]] - g[idx[r]]) / h;
                }
                for (int r = 0; r < m; r++) jac[r, m] = -g[idx[r]];
                var d = SolveLinear(jac, m); if (d == null) return null;
                double biggest = 0.0; foreach (var v in d) biggest = Math.Max(biggest, Math.Abs(v));
                double damp = biggest > 5.0 ? 5.0 / biggest : 1.0;
                bool improved = false;
                for (int k = 0; k < 25 && !improved; k++, damp *= 0.5)
                {
                    var wn = (double[])w.Clone(); for (int c = 0; c < m; c++) wn[idx[c]] += damp * d[c];
                    var gn = Residual(cut, wn); if (gn == null) continue;
                    double nn = Norm(gn);
                    if (nn < norm) { w = wn; g = gn; norm = nn; improved = true; }
                }
                if (!improved) break;
            }
            return norm <= 100.0 * FeedTolerance ? w : null;    // accept the round-off floor, nothing worse
        }

        private static double[]? SolveLinear(double[,] m, int n)
        {
            for (int c = 0; c < n; c++)
            {
                int p = c; for (int r = c + 1; r < n; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[p, c])) p = r;
                if (!(Math.Abs(m[p, c]) > 1e-300)) return null;
                if (p != c) for (int k = c; k <= n; k++) { double t = m[c, k]; m[c, k] = m[p, k]; m[p, k] = t; }
                for (int r = c + 1; r < n; r++) { double f = m[r, c] / m[c, c]; for (int k = c; k <= n; k++) m[r, k] -= f * m[c, k]; }
            }
            var x = new double[n];
            for (int r = n - 1; r >= 0; r--) { double s = m[r, n]; for (int k = r + 1; k < n; k++) s -= m[r, k] * x[k]; x[r] = s / m[r, r]; }
            return x;
        }

        private double[] LogRatios(double[] x)
        {
            var w = new double[_nc];
            for (int i = 0; i < _nc; i++) if (_z[i] > 0.0) w[i] = Math.Log(Math.Max(x[i], 1e-250) / Math.Max(x[_ref], 1e-250));
            return w;
        }

        /// <summary>
        /// Starting point: the cross-flow retentate at the same stage cut (coarse forward march), as log ratios.
        /// Null if the driving force vanishes on the way.
        /// </summary>
        private double[]? TryCrossFlowOutlet(double cut)
        {
            const int steps = 200;
            var r = (double[])_z.Clone(); double R = 1.0, q = Math.Pow(1.0 - cut, 1.0 / steps);
            for (int k = 0; k < steps; k++)
            {
                var x = PlugFlowModel.Fractions(r, _nc);
                double[] y;
                try { y = LocalPermeateSolver.Solve(x, _permeance, _gamma, _aIn, _bIn); }
                catch (InvalidOperationException) { return null; }
                double drive = 0.0; for (int i = 0; i < _nc; i++) drive += _beta[i] * (_a[i] * x[i] - _gamma * _b[i] * y[i]);
                if (drive <= 1e-14) return null;
                // d ln r_i / d ln R = y_i/x_i, frozen over the step, which keeps every component positive.
                double s = 0.0; R *= q;
                for (int i = 0; i < _nc; i++) { r[i] = x[i] > 0.0 ? r[i] * Math.Pow(q, y[i] / x[i]) : 0.0; s += r[i]; }
                if (!(s > 0.0)) return null;
                for (int i = 0; i < _nc; i++) r[i] *= R / s;
            }
            return LogRatios(r);
        }

        // ---- the march, from the retentate outlet to the feed ----

        /// <summary>
        /// Marches from the outlet (retentate flow 1−θ, permeate flow 0) to the feed end (1, θ), with steps of constant
        /// ratio in the retentate flow. Returns the loading, or +∞ if the driving force vanishes on the way.
        /// </summary>
        private double March(double cut, double[] outlet, double[]? feed, List<Node>? nodes)
        {
            var r = new double[_nc]; var v = new double[_nc]; var f = new double[_nc]; var rm = new double[_nc];
            var G = new double[_nc]; var K = new double[_nc];
            double R0 = 1.0 - cut, R = R0, V = 0.0, loading = 0.0, logStep = -Math.Log(R0) / _n;
            for (int i = 0; i < _nc; i++) r[i] = R * outlet[i];
            for (int k = 0; k < _n; k++)
            {
                double Rn = k == _n - 1 ? 1.0 : R0 * Math.Exp((k + 1) * logStep), d = Rn - R;
                double s = HalfStep(r, R, v, V, 0.5 * d, f, G, K);
                if (double.IsInfinity(s)) return s;
                nodes?.Add(MakeNode(loading, r, v, V, f));
                for (int i = 0; i < _nc; i++) rm[i] = r[i] + f[i];
                s = HalfStep(rm, R + 0.5 * d, v, V, 0.5 * d, f, G, K);       // retentate composition at mid-step
                if (double.IsInfinity(s)) return s;
                for (int i = 0; i < _nc; i++) { r[i] += 2.0 * f[i]; v[i] += 2.0 * f[i]; }
                R = Rn; V += d; loading += 2.0 * s;
            }
            nodes?.Add(MakeNode(loading, r, v, V, f));
            if (feed != null) Array.Copy(r, feed, _nc);
            return loading;
        }

        // At the closed end (V = 0) the permeate composition is that of the first permeating amount f.
        private Node MakeNode(double loading, double[] r, double[] v, double V, double[] f) => new Node
        {
            Loading = loading, Permeate = V,
            X = PlugFlowModel.Fractions(r, _nc), Y = PlugFlowModel.Fractions(V > 0.0 ? v : f, _nc)
        };

        /// <summary>
        /// Loading s over which the amount h permeates into a permeate stream (v, V), with the driving permeate
        /// composition taken at the end of the half step, y = (v + f)/(V + h). A component permeates only if it has a
        /// driving force, which does not depend on s; Σ f_i(s) is then concave and increasing, so Newton from s = 0
        /// converges monotonically. Fills f with the component amounts; returns +∞ if h cannot permeate.
        /// </summary>
        private double HalfStep(double[] r, double R, double[] v, double V, double h, double[] f, double[] G, double[] K)
        {
            double W = V + h, limit = 0.0;
            for (int i = 0; i < _nc; i++)
            {
                G[i] = _beta[i] * _a[i] * r[i] / R; K[i] = _beta[i] * _gamma * _b[i];
                if (!(W * G[i] > K[i] * v[i])) { G[i] = 0.0; K[i] = 0.0; }
                else limit += K[i] > 0.0 ? W * G[i] / K[i] - v[i] : double.PositiveInfinity;
            }
            if (limit <= h * (1.0 + 1e-12)) return double.PositiveInfinity;
            double s = 0.0;
            for (int it = 0; it < 500; it++)
            {
                double e = -h, de = 0.0;
                for (int i = 0; i < _nc; i++)
                {
                    if (G[i] <= 0.0) continue;
                    double den = W + s * K[i], num = W * G[i] - K[i] * v[i];
                    e += s * num / den; de += num * W / (den * den);
                }
                double step = -e / de; s += step;
                if (Math.Abs(step) <= 1e-14 * s) break;
            }
            double total = 0.0;
            for (int i = 0; i < _nc; i++) { f[i] = G[i] > 0.0 ? s * (W * G[i] - K[i] * v[i]) / (W + s * K[i]) : 0.0; total += f[i]; }
            for (int i = 0; i < _nc; i++) f[i] *= h / total;
            return s;
        }
    }
}
