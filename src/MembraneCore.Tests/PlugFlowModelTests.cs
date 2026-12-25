using System;
using MembraneCore;
using MembraneCore.Models;
using Xunit;
using Xunit.Abstractions;

namespace MembraneCore.Tests
{
    /// <summary>
    /// Validates the co-/counter-current plug-flow models. Counter-current has exact literature targets
    /// (Dias et al. 2020, Shindo columns of Tables 4 &amp; 5). Co-current has no tabulated target, so it is
    /// checked by invariants and the physical separation ordering counter ≥ cross ≥ co (at equal stage cut).
    /// Case-2 uses the corrected S_H2 = 4.80e-10 (see CrossFlowModelTests remarks).
    /// </summary>
    public class PlugFlowModelTests
    {
        private readonly ITestOutputHelper _out;
        public PlugFlowModelTests(ITestOutputHelper o) { _out = o; }

        private static void Close(double expected, double actual, double tol, string what)
            => Assert.True(Math.Abs(actual - expected) <= tol,
                $"{what}: expected {expected} ± {tol}, got {actual} (Δ={Math.Abs(actual - expected):E2})");

        // Shindo counter-current, Case 1 (Table 4): NH3 0.7368, H2 0.2010, N2 0.0622 @ θ=0.3745
        [Fact]
        public void Case1_CounterCurrent_MatchesShindo_Table4()
        {
            var feed = new[] { 0.45, 0.25, 0.30 };
            var S = new[] { 2.63e-10, 8.35e-11, 1.72e-11 };
            var r = PlugFlowModel.SolveByStageCut(feed, S, 0.13, FlowPattern.CounterCurrent, 0.3745);
            _out.WriteLine($"C1 counter permeate: NH3={r.PermeateComposition[0]:F4} H2={r.PermeateComposition[1]:F4} N2={r.PermeateComposition[2]:F4}");
            Close(0.7368, r.PermeateComposition[0], 0.01, "NH3");
            Close(0.2010, r.PermeateComposition[1], 0.01, "H2");
            Close(0.0622, r.PermeateComposition[2], 0.01, "N2");
            Assert.True(r.MassBalanceResidual < 1e-9);
        }

        // Shindo counter-current, Case 2 (Table 5): H2 0.4742, CH4 0.0909, CO 0.1793, N2 0.1065, CO2 0.1495 @ θ=0.4146
        [Fact]
        public void Case2_CounterCurrent_MatchesShindo_Table5()
        {
            var feed = new[] { 0.30, 0.10, 0.25, 0.15, 0.20 };
            var S = new[] { 4.80e-10, 1.91e-10, 1.40e-10, 1.38e-10, 1.48e-10 };
            var r = PlugFlowModel.SolveByStageCut(feed, S, 0.10, FlowPattern.CounterCurrent, 0.4146);
            _out.WriteLine($"C2 counter permeate: H2={r.PermeateComposition[0]:F4} CH4={r.PermeateComposition[1]:F4} CO={r.PermeateComposition[2]:F4} N2={r.PermeateComposition[3]:F4} CO2={r.PermeateComposition[4]:F4}");
            Close(0.4742, r.PermeateComposition[0], 0.01, "H2");
            Close(0.0909, r.PermeateComposition[1], 0.01, "CH4");
            Close(0.1793, r.PermeateComposition[2], 0.01, "CO");
            Close(0.1065, r.PermeateComposition[3], 0.01, "N2");
            Close(0.1495, r.PermeateComposition[4], 0.01, "CO2");
            Assert.True(r.MassBalanceResidual < 1e-9);
        }

        [Fact]
        public void SeparationOrdering_Counter_ge_Cross_ge_Co()
        {
            // Fast-component permeate purity at equal stage cut: counter-current ≥ cross ≥ co-current.
            var feed = new[] { 0.45, 0.25, 0.30 };
            var S = new[] { 2.63e-10, 8.35e-11, 1.72e-11 };
            double theta = 0.30;
            double co = PlugFlowModel.SolveByStageCut(feed, S, 0.13, FlowPattern.CoCurrent, theta).PermeateComposition[0];
            double cross = CrossFlowModel.SolveByStageCut(feed, S, 0.13, theta).PermeateComposition[0];
            double counter = PlugFlowModel.SolveByStageCut(feed, S, 0.13, FlowPattern.CounterCurrent, theta).PermeateComposition[0];
            _out.WriteLine($"NH3 permeate @θ0.30: co={co:F4} cross={cross:F4} counter={counter:F4}");
            Assert.True(counter >= cross - 1e-3, $"counter {counter} !>= cross {cross}");
            Assert.True(cross >= co - 1e-3, $"cross {cross} !>= co {co}");
        }

        [Theory]
        [InlineData(FlowPattern.CoCurrent)]
        [InlineData(FlowPattern.CounterCurrent)]
        public void MassBalanceCloses_AndFractionsSumToOne(FlowPattern pattern)
        {
            var feed = new[] { 0.30, 0.10, 0.25, 0.15, 0.20 };
            var S = new[] { 4.80e-10, 1.91e-10, 1.40e-10, 1.38e-10, 1.48e-10 };
            var r = PlugFlowModel.SolveByStageCut(feed, S, 0.10, pattern, 0.35);
            Assert.True(r.MassBalanceResidual < 1e-9);
            double ps = 0, rs = 0;
            for (int i = 0; i < feed.Length; i++) { ps += r.PermeateComposition[i]; rs += r.RetentateComposition[i]; }
            Assert.Equal(1.0, ps, 9);
            Assert.Equal(1.0, rs, 9);
        }

        [Theory]
        [InlineData(FlowPattern.CoCurrent)]
        [InlineData(FlowPattern.CounterCurrent)]
        public void FastGasEnriched_InPermeate(FlowPattern pattern)
        {
            var feed = new[] { 0.45, 0.25, 0.30 };
            var S = new[] { 2.63e-10, 8.35e-11, 1.72e-11 };
            var r = PlugFlowModel.SolveByStageCut(feed, S, 0.13, pattern, 0.3);
            Assert.True(r.PermeateComposition[0] > feed[0], "fast gas enriched in permeate");
            Assert.True(r.RetentateComposition[0] < feed[0], "fast gas depleted in retentate");
        }

        // Stage cut and compositions are intensive: they depend on area and feed flow only through A/F.
        [Theory]
        [InlineData(FlowPattern.CrossFlow, 0.1)]
        [InlineData(FlowPattern.CrossFlow, 138.0)]
        [InlineData(FlowPattern.CoCurrent, 0.1)]
        [InlineData(FlowPattern.CoCurrent, 138.0)]
        [InlineData(FlowPattern.CounterCurrent, 0.1)]
        [InlineData(FlowPattern.CounterCurrent, 138.0)]
        public void SolveByArea_DependsOnlyOnAreaPerFeedFlow(FlowPattern pattern, double feedFlow)
        {
            var feed = new[] { 0.10, 0.90 };
            var S = new[] { 3.0e-8, 1.5e-9 };
            const double Pr = 60e5, Pp = 2e5, areaPerFeed = 14.0;
            var unit = PlugFlowModel.SolveByArea(feed, 1.0, S, Pr, Pp, pattern, areaPerFeed);
            var scaled = PlugFlowModel.SolveByArea(feed, feedFlow, S, Pr, Pp, pattern, areaPerFeed * feedFlow);
            Close(unit.StageCut, scaled.StageCut, 1e-9, "stage cut");
            Close(unit.PermeateComposition[0], scaled.PermeateComposition[0], 1e-9, "permeate CO2");
            Close(unit.PermeateMolarFlow, scaled.PermeateMolarFlow / feedFlow, 1e-9, "permeate flow per feed");
        }

        // As the area tends to zero the total permeate flow must equal area x the inlet flux, in mol/s.
        [Fact]
        public void CoCurrent_SmallArea_PermeateFlowEqualsInletFluxTimesArea()
        {
            var feed = new[] { 0.10, 0.90 };
            var S = new[] { 3.0e-8, 1.5e-9 };
            const double Pr = 60e5, Pp = 2e5, F = 138.0, A = 0.1;
            var y = MembraneCore.Solvers.LocalPermeateSolver.Solve(feed, S, Pp / Pr);
            double expected = 0.0;
            for (int i = 0; i < feed.Length; i++) expected += A * S[i] * (Pr * feed[i] - Pp * y[i]);
            var r = PlugFlowModel.SolveByArea(feed, F, S, Pr, Pp, FlowPattern.CoCurrent, A);
            Close(1.0, r.PermeateMolarFlow / expected, 1e-3, "permeate flow / (inlet flux x area)");
        }

        // Co-current flow against experiment: Shindo et al., J. Chem. Eng. Japan 18(6) (1985) 485-489, Figs. 3-4
        // (He/O2/Ar, microporous glass, 407 K; digitized, see docs/techref/figures/data/shindo_cocurrent_measured.csv).
        // Nothing is fitted: area, thickness and permeabilities are the values the paper tabulates.
        [Theory]
        [InlineData(175.0, 21.1, 0.519, 0.446, 0.276, 0.276, 0.34, 0.315, 0.34)]
        [InlineData(175.0, 22.8, 0.482, 0.45, 0.275, 0.274, 0.346, 0.316, 0.334)]
        [InlineData(175.0, 25.6, 0.432, 0.45, 0.271, 0.279, 0.351, 0.312, 0.333)]
        [InlineData(175.0, 28.4, 0.392, 0.459, 0.269, 0.269, 0.353, 0.315, 0.327)]
        [InlineData(175.0, 33.5, 0.338, 0.466, 0.268, 0.264, 0.361, 0.307, 0.329)]
        [InlineData(175.0, 38.7, 0.293, 0.47, 0.267, 0.262, 0.365, 0.307, 0.324)]
        [InlineData(175.0, 46.5, 0.242, 0.474, 0.263, 0.26, 0.372, 0.304, 0.322)]
        [InlineData(175.0, 58.2, 0.195, 0.474, 0.259, 0.259, 0.378, 0.302, 0.32)]
        [InlineData(216.0, 31.4, 0.546, 0.454, 0.277, 0.266, 0.318, 0.329, 0.346)]
        [InlineData(216.0, 34.7, 0.5, 0.461, 0.272, 0.265, 0.318, 0.327, 0.343)]
        [InlineData(216.0, 39.0, 0.449, 0.467, 0.27, 0.261, 0.331, 0.321, 0.339)]
        [InlineData(216.0, 44.5, 0.396, 0.475, 0.266, 0.259, 0.341, 0.317, 0.336)]
        [InlineData(216.0, 51.6, 0.348, 0.487, 0.266, 0.25, 0.348, 0.316, 0.331)]
        [InlineData(216.0, 59.2, 0.302, 0.491, 0.264, 0.247, 0.353, 0.314, 0.33)]
        [InlineData(216.0, 70.0, double.NaN, 0.495, 0.257, 0.246, 0.361, 0.312, 0.323)]
        public void CoCurrent_ReproducesShindo1985Experiment(double phKPa, double feedMicromol, double cut,
            double yHe, double yO2, double yAr, double xHe, double xO2, double xAr)
        {
            var feed = new[] { 0.397, 0.304, 0.299 };
            const double thickness = 1.4e-3, area = 151e-4, permeatePressure = 101e3;
            var S = new[] { 28.5e-12 / thickness, 10.1e-12 / thickness, 9.20e-12 / thickness };
            var r = PlugFlowModel.SolveByArea(feed, feedMicromol * 1e-6, S, phKPa * 1e3, permeatePressure, FlowPattern.CoCurrent, area);
            var y = new[] { yHe, yO2, yAr }; var x = new[] { xHe, xO2, xAr };
            _out.WriteLine("DEV " + string.Join(" ", phKPa, feedMicromol, r.StageCut - cut,
                r.PermeateComposition[0] - yHe, r.PermeateComposition[1] - yO2, r.PermeateComposition[2] - yAr,
                r.RetentateComposition[0] - xHe, r.RetentateComposition[1] - xO2, r.RetentateComposition[2] - xAr));
            if (!double.IsNaN(cut)) Close(cut, r.StageCut, 0.02, "stage cut");
            for (int i = 0; i < 3; i++)
            {
                Close(y[i], r.PermeateComposition[i], 0.02, $"permeate[{i}]");
                Close(x[i], r.RetentateComposition[i], 0.02, $"retentate[{i}]");
            }
        }

        [Fact]
        public void CellCount_Converged()
        {
            var feed = new[] { 0.45, 0.25, 0.30 };
            var S = new[] { 2.63e-10, 8.35e-11, 1.72e-11 };
            var coarse = PlugFlowModel.SolveByStageCut(feed, S, 0.13, FlowPattern.CounterCurrent, 0.3745, 150);
            var fine = PlugFlowModel.SolveByStageCut(feed, S, 0.13, FlowPattern.CounterCurrent, 0.3745, 800);
            for (int i = 0; i < feed.Length; i++)
                Close(fine.PermeateComposition[i], coarse.PermeateComposition[i], 5e-3, $"cell-convergence[{i}]");
        }
    }
}
