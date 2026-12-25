using System;
using System.Linq;
using MembraneCore.Models;
using MembraneCore.Solvers;
using Xunit;

namespace MembraneCore.Tests
{
    /// <summary>
    /// Co- and counter-current solves against independent reference solutions of the same differential balances
    /// (docs/techref/figures/reference_plugflow.py: adaptive integration, residual below 1e-9). They cover high pressure ratios and
    /// depleted retentates, where a fixed-point iteration of the permeate profile does not converge.
    /// </summary>
    public class PlugFlowReferenceTests
    {
        private static readonly double[] Glass = { 28.5e-12 / 1.4e-3, 10.1e-12 / 1.4e-3, 9.20e-12 / 1.4e-3 };
        private static readonly double[] GlassFeed = { 0.397, 0.304, 0.299 };
        private static readonly double[] Co2Feed = { 0.10, 0.90 };
        private static readonly double[] Co2Perm = { 3.0e-8, 1.5e-9 };
        private static readonly double[] FlueFeed = { 0.20, 0.07, 0.73 };
        private static readonly double[] FluePerm = { 3.89e-7, 3.11e-8, 1.44e-8 };

        private static void Close(double expected, double actual, double tol, string what) =>
            Assert.True(Math.Abs(expected - actual) <= tol, $"{what}: expected {expected}, got {actual}");

        [Theory]
        [InlineData(21.1, 0.532825, 0.476872, 0.305905)]
        [InlineData(46.5, 0.245587, 0.492792, 0.365817)]
        public void CounterCurrent_Glass_MatchesReference(double micromol, double cut, double yHe, double xHe)
        {
            var r = PlugFlowModel.SolveByArea(GlassFeed, micromol * 1e-6, Glass, 175e3, 101e3, FlowPattern.CounterCurrent, 151e-4);
            Close(cut, r.StageCut, 3e-4, "cut"); Close(yHe, r.PermeateComposition[0], 3e-4, "yHe"); Close(xHe, r.RetentateComposition[0], 3e-4, "xHe");
        }

        [Theory]
        [InlineData(6, 0.183219, 0.401125, 0.032452)]
        [InlineData(15, 0.133279, 0.306274, 0.068280)]
        [InlineData(20, 0.111149, 0.257110, 0.080354)]
        [InlineData(30, 0.076662, 0.187585, 0.092728)]
        public void CounterCurrent_HighPermeatePressure_MatchesReference(double ppBar, double cut, double y, double x)
        {
            var r = PlugFlowModel.SolveByArea(Co2Feed, 1.0, Co2Perm, 60e5, ppBar * 1e5, FlowPattern.CounterCurrent, 14.0);
            Close(cut, r.StageCut, 3e-4, "cut"); Close(y, r.PermeateComposition[0], 3e-4, "y"); Close(x, r.RetentateComposition[0], 3e-4, "x");
        }

        [Fact]
        public void CounterCurrent_FlueGas_90PercentRecovery_AtReferenceStageCut()
        {
            var r = PlugFlowModel.SolveByStageCut(FlueFeed, FluePerm, 0.12, FlowPattern.CounterCurrent, 0.320612);
            Close(0.320612, r.StageCut, 1e-6, "cut");
            Close(0.90, r.ComponentRecovery[0], 5e-4, "recovery");
            Close(0.561426, r.PermeateComposition[0], 5e-4, "y");
        }

        [Fact]
        public void CoCurrent_Shindo_MatchesIndependentIntegration()   // perfect mixing would give 0.6853 / 0.4261
        {
            var c1 = PlugFlowModel.SolveByStageCut(new[] { 0.45, 0.25, 0.30 }, new[] { 2.63e-10, 8.35e-11, 1.72e-11 }, 0.13, FlowPattern.CoCurrent, 0.3745);
            Close(0.72882, c1.PermeateComposition[0], 1e-4, "NH3"); Close(0.20752, c1.PermeateComposition[1], 1e-4, "H2"); Close(0.06366, c1.PermeateComposition[2], 1e-4, "N2");
        }

        [Theory]
        [InlineData(FlowPattern.CoCurrent)]
        [InlineData(FlowPattern.CounterCurrent)]
        public void StageCut_RisesMonotonicallyWithArea_UpToFullPermeation(FlowPattern pattern)
        {
            foreach (double gamma in new[] { 0.0, 0.03, 0.3, 0.7, 0.9 })
            {
                double last = 0.0;
                foreach (double area in new[] { 0.01, 0.1, 1.0, 5.0, 20.0, 60.0, 100.0, 150.0, 400.0, 5000.0, 1e6 })
                {
                    var r = PlugFlowModel.SolveByArea(Co2Feed, 1.0, Co2Perm, 60e5, gamma * 60e5, pattern, area);
                    Assert.True(r.StageCut >= last - 1e-9 && r.StageCut <= 1.0 + 1e-12, $"gamma={gamma} A={area}: {last} -> {r.StageCut}");
                    for (int i = 0; i < 2; i++)
                        Close(Co2Feed[i], r.StageCut * r.PermeateComposition[i] + (1 - r.StageCut) * r.RetentateComposition[i], 1e-8, "balance");
                    last = r.StageCut;
                }
                Assert.True(last > 0.999, $"gamma={gamma}: {last}");
            }
        }

        [Theory]
        [InlineData(0.3)]
        [InlineData(0.9)]
        [InlineData(0.99)]
        [InlineData(0.9999)]
        public void FlowPatternRanking_HoldsUpToUnitPressureRatio(double gamma)
        {
            foreach (double area in new[] { 10.0, 100.0 })
            {
                double T(FlowPattern p) => PlugFlowModel.SolveByArea(Co2Feed, 1.0, Co2Perm, 60e5, gamma * 60e5, p, area).StageCut;
                double co = T(FlowPattern.CoCurrent), cross = T(FlowPattern.CrossFlow), counter = T(FlowPattern.CounterCurrent);
                Assert.True(co <= cross + 5e-5 && cross <= counter + 5e-5, $"A={area}: co {co}, cross {cross}, counter {counter}");
            }
        }

        [Fact]
        public void CounterCurrent_AreaAndStageCutModes_AreConsistent()
        {
            foreach (double cut in new[] { 0.05, 0.3, 0.6, 0.9, 0.99 })
            {
                double area = PlugFlowModel.RequiredArea(Co2Feed, 138.0, Co2Perm, 60e5, 2e5, FlowPattern.CounterCurrent, cut);
                Close(cut, PlugFlowModel.SolveByArea(Co2Feed, 138.0, Co2Perm, 60e5, 2e5, FlowPattern.CounterCurrent, area).StageCut, 1e-6, "cut");
            }
        }

        [Fact]
        public void CounterCurrent_RandomMulticomponentCases_CloseTheFeedBalance()
        {
            var rnd = new Random(7);
            for (int k = 0; k < 150; k++)
            {
                int n = rnd.Next(2, 6);
                var z = Enumerable.Range(0, n).Select(_ => 0.02 + rnd.NextDouble()).ToArray(); double s = z.Sum(); z = z.Select(v => v / s).ToArray();
                var q = Enumerable.Range(0, n).Select(_ => 1e-7 * Math.Pow(10, -3 * rnd.NextDouble())).ToArray();
                double gamma = 0.95 * rnd.NextDouble(), cut = 0.02 + 0.95 * rnd.NextDouble();
                var r = PlugFlowModel.SolveByStageCut(z, q, gamma, FlowPattern.CounterCurrent, cut);
                Close(cut, r.StageCut, 1e-9, $"case {k} cut");
                Assert.True(r.MassBalanceResidual < 1e-8, $"case {k}: residual {r.MassBalanceResidual}");
            }
        }

        // With fugacity coefficients every case with a driving force at the feed must converge, and the others must say so.
        [Fact]
        public void CounterCurrent_Fugacity_ConvergesWheneverTheFeedCanPermeate()
        {
            var rnd = new Random(3); int solved = 0, refused = 0;
            for (int k = 0; k < 300; k++)
            {
                int n = rnd.Next(2, 7);
                double[] Draw(Func<double> f) => Enumerable.Range(0, n).Select(_ => f()).ToArray();
                var z = Draw(() => 0.001 + rnd.NextDouble()); double sum = z.Sum(); z = z.Select(v => v / sum).ToArray();
                var q = Draw(() => 1e-7 * Math.Pow(10, -3.5 * rnd.NextDouble()));
                var a = Draw(() => 0.6 + 0.4 * rnd.NextDouble()); var b = Draw(() => 0.95 + 0.05 * rnd.NextDouble());
                double g = 0.9 * rnd.NextDouble(), area = Math.Pow(10, -2 + 5 * rnd.NextDouble());
                bool drive = Enumerable.Range(0, n).Sum(i => a[i] * z[i] / b[i]) > g;
                if (drive)
                {
                    try
                    {
                        var r = PlugFlowModel.SolveByArea(z, 1.0, q, 60e5, g * 60e5, FlowPattern.CounterCurrent, area, a: a, b: b);
                        Assert.True(r.MassBalanceResidual < 1e-8, $"case {k}: residual {r.MassBalanceResidual}"); solved++;
                    }
                    catch (InvalidOperationException e) when (e.Message.Contains("did not converge"))
                    {
                        // Documented limit: tolerated only where nearly all of the feed has permeated.
                        double cross = CrossFlowModel.SolveByArea(z, 1.0, q, 60e5, g * 60e5, area, a: a, b: b).StageCut;
                        Assert.True(cross > 0.95, $"case {k}: not converged at a cross-flow stage cut of {cross}");
                    }
                }
                else
                {
                    var e = Assert.Throws<InvalidOperationException>(() => PlugFlowModel.SolveByArea(z, 1.0, q, 60e5, g * 60e5, FlowPattern.CounterCurrent, area, a: a, b: b));
                    Assert.Contains("driving force", e.Message); refused++;
                }
            }
            Assert.True(solved > 200 && refused > 10, $"{solved} solved, {refused} refused");
        }

        [Theory]
        [InlineData(1e-9)]
        [InlineData(3.35e-10)]
        [InlineData(1e-12)]
        public void LocalPermeate_DependsOnlyOnPermeanceRatios(double scale)
        {
            var rnd = new Random(11);
            for (int k = 0; k < 500; k++)
            {
                int n = rnd.Next(2, 7);
                var x = Enumerable.Range(0, n).Select(_ => rnd.NextDouble() + 1e-6).ToArray();
                var S = Enumerable.Range(0, n).Select(_ => Math.Pow(10, -3 * rnd.NextDouble())).ToArray();
                double g = 0.001 + 0.998 * rnd.NextDouble();
                var y1 = LocalPermeateSolver.Solve(x, S, g);
                var y2 = LocalPermeateSolver.Solve(x, S.Select(v => v * scale).ToArray(), g);
                for (int i = 0; i < n; i++) Close(y1[i], y2[i], 1e-8, $"case {k} y[{i}]");
            }
        }
    }
}
