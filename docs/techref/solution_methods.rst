.. _solution_methods:

==========================
Numerical Solution Methods
==========================

This chapter details the numerical schemes behind the models of Part II. Every
scheme is chosen for **robustness inside a flowsheet solver**: no user-supplied
initial guesses, no singularities at the operating limits, and deterministic
convergence.

.. _sec-local-permeate-solver:

The local permeate solver (singularity-free)
============================================

At every integration step the local permeate composition must be found from the
implicit set :eq:`eq-yi-reduced`. A naive fixed-point iteration
:math:`y_i \leftarrow S_i(x_i-\gamma y_i)/\sum_k S_k(x_k-\gamma y_k)` is slow and
becomes ill-conditioned as the driving force vanishes (the pressure ratio
:math:`\gamma` approaching unity, or near retentate exhaustion), where the
denominator collapses. The implementation instead reformulates the problem as a
**single scalar root-find** with no singularity.

Introduce the scalar :math:`t = \sum_k S_k(x_k - \gamma y_k)` (the reduced total
flux, the common denominator of :eq:`eq-yi-reduced`). Then each permeate mole
fraction is *explicit* in :math:`t`,

.. math::
   :label: eq-yk-t

   y_k \;=\; \frac{S_k\,x_k}{t + S_k\,\gamma} ,

and the closure :math:`\sum_k y_k = 1` becomes a single equation in :math:`t`,

.. math::
   :label: eq-Ht

   H(t) \;=\; \sum_k \frac{S_k\,x_k}{t + S_k\,\gamma} - 1 \;=\; 0 .

For :math:`0 < \gamma < 1` and :math:`t \ge 0`, every denominator
:math:`t + S_k\gamma` is bounded below by :math:`S_k\gamma > 0` --- **the
singularity is gone**. :math:`H(t)` is strictly decreasing, with
:math:`H(0^+) > 0` and :math:`H(\sum_k S_k x_k) < 0`, so the root is unique and
bracketed in :math:`\bigl(0,\ \sum_k S_k x_k\bigr)`; at the edges
:math:`\gamma = 0` or :math:`\gamma = 1` the root sits on an endpoint. It is solved by **bisection with a Newton
acceleration** (:math:`H'(t) = -\sum_k S_k x_k/(t+S_k\gamma)^2` is available in
closed form), giving quadratic convergence with a guaranteed-bracket fallback.
The permeate mole fractions then follow explicitly from :eq:`eq-yk-t`. This
solver is exercised by 16 dedicated unit tests spanning binary and
multicomponent feeds and the :math:`\gamma\to0` and high-selectivity limits.

.. _sec-crossflow-integration:

Cross-flow integration
=======================

The cross-flow model is integrated by one of two marches, depending on whether
the stage cut or the membrane area is specified.

``SolveByStageCut`` (design mode) marches the composition ODE
:eq:`eq-cf-composition` in the stage cut :math:`\theta` from zero to the target
with a fixed-step **fourth-order Runge--Kutta** integrator (default 2000 steps),
evaluating the local permeate solver at each stage and accumulating the **area**
by the quadrature :eq:`eq-cf-area-quad`,
:math:`a \mathrel{+}= \Delta R / J_\mathrm{tot}(x)`, from the local total flux
:eq:`eq-total-flux`.

``SolveByArea`` (rating mode) marches the component molar flows in the area
:math:`a` from the feed end with an explicit **forward-Euler** step (default 4000
equal steps over the specified area).

Both record the profile samples (:ref:`sec-profiles`) at 100 evenly spaced
positions. The RK4 stage-cut march reproduces the Shindo benchmark to
:math:`\sim2\times10^{-4}` (:ref:`sec-val-shindo`); the step counts are
compile-time constants that trade runtime for accuracy and are far below the
point of diminishing returns.

.. _sec-counter-bvp:

Counter-current boundary-value problem
======================================

Counter-current (:eq:`eq-fp-perm`) is a two-point BVP: the permeate flow is zero
at the retentate outlet (:math:`a=A`) but the permeate composition at the feed
end is unknown. For a given stage cut the balances are marched **from the
retentate outlet to the feed**, with the permeate flow as the independent
variable, so both end flows are known and each step is one scalar equation with a
unique root. The only unknowns are the outlet mole fractions, found by a damped
Newton iteration on their logarithmic ratios until the march reproduces the feed.
The area follows from the march; when the area is specified, the stage cut is
found by a bracketed root-find. A solve that does not reproduce the feed raises an
error. This can happen when practically all of the feed has permeated (stage cut
above about 0.98) and the permeances span several orders of magnitude.

Releases up to 0.4.0 used an undamped fixed-point iteration of the permeate
profile that could fail to converge at pressure ratios above about 0.1 or with a
depleted retentate, and returned the last iterate without a warning.
Counter-current results from those releases should be recalculated.

Co-current is an initial-value problem marched once from the feed end. Both
patterns use an implicit midpoint rule in the permeate composition, which handles
the zero-flow end and stays stable as :math:`\gamma\to1`. They are validated in
:ref:`sec-val-shindo` and :ref:`sec-val-cocurrent`.

.. _sec-required-area:

Design mode: required-area root-find
====================================

In design mode the target is a stage cut and the unknown is the area. Since
:math:`\theta(A)` is continuous and **monotonically increasing** in :math:`A`
(more area always permeates more), the required area is found by **bracketing +
bisection**: an upper bound is grown geometrically (:math:`A \times 4`) until the
solved stage cut exceeds the target, then the bracket is halved until
:math:`|\theta - \theta_\mathrm{target}| < 10^{-6}`. Each evaluation is a full
model solve, but profiles are switched off during the search and only computed
once for the final area, so the cost is a few tens of cheap solves.

.. _sec-temperature-solve:

Temperature root-find (energy balance)
======================================

Each outlet temperature in :eq:`eq-energy` is the solution of
:math:`h(T,p,\vec x) = h_\mathrm{target}` for :math:`T`. Molar enthalpy is
monotone increasing in :math:`T` (:math:`c_p > 0`), so the solve is a
**bracketed bisection with a secant hint**: an initial bracket of
:math:`T_\mathrm{guess} \pm 300~\mathrm{K}` is expanded until it straddles the
root, then contracted with a secant/bisection hybrid until the enthalpy residual
falls below :math:`10^{-6}` of its scale. The scheme uses **only enthalpy
evaluations** --- it does not require the property package to expose a
pressure--enthalpy flash --- which is what makes the energy layer portable
across PMEs. Profile temperatures reuse the previous point's temperature as the
warm-start guess, so each profile point converges in a couple of iterations.

.. _sec-enthalpy-provider:

The enthalpy provider
=====================

:class:`EnthalpyProvider` is the adapter's implementation of the core's
:class:`IEnthalpyProvider` port. To evaluate :math:`h(T,p,\vec x)` it:

#. clones a **private scratch Material Object** from the feed
   (``CreateMaterial``) so the real feed/retentate/permeate objects are never
   disturbed;
#. sets the overall :math:`T,p,\vec x` and a unit total flow;
#. flashes at :math:`T,p` (``CalcEquilibrium``) to establish the present phases;
#. calls ``CalcSinglePhaseProp("enthalpy")`` on each present phase and reads it
   back with ``GetSinglePhaseProp``, summing the phase enthalpies weighted by
   phase fraction to get the overall molar enthalpy.

The scratch material is created once and reused for all queries in a solve, then
released. A one-shot ``TryProbe`` at the start lets ``Calculate`` decide, before
writing any stream, whether the property package can deliver enthalpies at all;
if not, the unit reports the reason and falls back to an isothermal result.

Tolerances and defaults
=======================

.. list-table::
   :header-rows: 1
   :widths: 46 24 30

   * - Quantity
     - Default
     - Set in
   * - Cross-flow RK4 steps (``SolveByStageCut``)
     - 2000
     - ``CrossFlowModel``
   * - Cross-flow forward-Euler steps (``SolveByArea``)
     - 4000
     - ``CrossFlowModel``
   * - Counter-current cells
     - 400
     - ``PlugFlowModel``
   * - Profile sample points
     - 100
     - adapter (``ProfilePoints``)
   * - Local-permeate root tolerance
     - :math:`\sim 10^{-12}`
     - ``LocalPermeateSolver``
   * - Required-area stage-cut tolerance
     - :math:`10^{-6}`
     - adapter (``RequiredArea``)
   * - Temperature enthalpy-residual tolerance
     - :math:`10^{-6}\times`\ scale
     - ``NonIsothermalEnergy``
