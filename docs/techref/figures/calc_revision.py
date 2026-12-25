"""Supporting calculations for the paper: consistency of the real-gas deviation at fixed area and at fixed
specification, sensitivity of the area to the permeance, apparent (partial-pressure) permeances, and robustness of
the local permeate solver. Independent Python implementation of the cross-flow model (RK4 in stage cut with an area
quadrature), so it also checks the C# core (data/ig_rg.csv). Run: python calc_revision.py"""
import csv, os
import numpy as np
from scipy.optimize import brentq
HERE = os.path.dirname(os.path.abspath(__file__)); DATA = os.path.join(HERE, "data")
def write(name, head, rows):
    with open(os.path.join(DATA, name), "w", newline="\n") as f:
        f.write(head + "\n"); [f.write(",".join(r if isinstance(r, str) else f"{r:.6g}" for r in row) + "\n") for row in rows]
    print("==", name); print(open(os.path.join(DATA, name)).read())

def phi_pr(T, P, x, Tc=np.array([304.13, 190.56]), Pc=np.array([73.77e5, 45.99e5]), w=np.array([.2236, .0115]), kij=.0919):
    R = 8.314462618; k = .37464 + 1.54226*w - .26992*w*w
    a = .45724*R*R*Tc**2/Pc*(1 + k*(1 - np.sqrt(T/Tc)))**2; b = .0778*R*Tc/Pc
    aij = np.sqrt(np.outer(a, a))*(1 - kij*(1 - np.eye(2))); am = x@aij@x; bm = x@b
    A, B = am*P/(R*T)**2, bm*P/(R*T)
    Z = max(r.real for r in np.roots([1, B-1, A-3*B*B-2*B, -(A*B-B*B-B**3)]) if abs(r.imag) < 1e-9); s = 2**.5
    return np.exp(b/bm*(Z-1) - np.log(Z-B) - A/(2*s*B)*(2*aij@x/am - b/bm)*np.log((Z+(1+s)*B)/(Z+(1-s)*B)))

def flux(x, Q, pr, pp, a, b):
    """total flux and local permeate composition from the bracketed scalar root H(t)=0"""
    w = Q*a*x; g = Q*b*pp/pr
    t = brentq(lambda t: (w/(t+g)).sum() - 1, 0, w.sum(), xtol=1e-22, rtol=1e-14)
    return t*pr, w/(t+g)
def march(z, Q, pr, pp, a, b, stop, n=600):
    """integrate dr/dcut=-y, dA/dcut=1/J until stop(cut, x, A) changes sign; feed = 1 mol/s"""
    d = 1/n; r = z.copy(); A = 0.; c = 0.
    def f(r):
        J, y = flux(r/r.sum(), Q, pr, pp, a, b); return -y, 1/J
    def step(r, A, h):
        k1, a1 = f(r); k2, a2 = f(r+h/2*k1); k3, a3 = f(r+h/2*k2); k4, a4 = f(r+h*k3)
        return r + h/6*(k1+2*k2+2*k3+k4), A + h/6*(a1+2*a2+2*a3+a4)
    while c < 1 - 2*d:
        r2, A2 = step(r, A, d)
        if stop(c+d, r2/r2.sum(), A2) <= 0:
            h = brentq(lambda h: stop(c+h, *(lambda q: (q[0]/q[0].sum(), q[1]))(step(r, A, h))), 0, d)
            r2, A2 = step(r, A, h); return c+h, r2/r2.sum(), A2
        r, A, c = r2, A2, c+d
    raise RuntimeError("specification not reached")
z = np.array([.10, .90]); Q = np.array([3.0e-8, 1.5e-9]); T, pp = 313.15, 2e5; one = np.ones(2)
spec = lambda c, x, A: x[0] - .02
area = lambda Ax: (lambda c, x, A: Ax - A)
A_fix = march(z, Q, 40e5, pp, one, one, lambda c, x, A: .30 - c)[2]      # area of the fixed-area study
core = {float(r["Pr_bar"]): (float(r["theta_ig"]), float(r["theta_rg"])) for r in csv.DictReader(open(os.path.join(DATA, "ig_rg.csv")))}
rows = []; b = phi_pr(T, pp, z)
for p in (30, 40, 50, 60, 70, 80):
    a = phi_pr(T, p*1e5, z)
    ti, tr = march(z, Q, p*1e5, pp, one, one, area(A_fix))[0], march(z, Q, p*1e5, pp, a, b, area(A_fix))[0]
    assert abs(ti-core[p][0]) < 2e-4 and abs(tr-core[p][1]) < 2e-4, (p, ti, tr, core[p])   # agrees with the C# core
    Ai, Ar = march(z, Q, p*1e5, pp, one, one, spec)[2], march(z, Q, p*1e5, pp, a, b, spec)[2]
    rows.append((p, a[0], a[1], 100*(ti/tr-1), 100*(1-Ai/Ar)))
write("realgas_consistency.csv", "Pr_bar,phiCO2,phiCH4,cut_overprediction_pct,area_underprediction_pct", rows)

a = phi_pr(T, 60e5, z); c0, x0, A0 = march(z, Q, 60e5, pp, a, b, spec); rows = []
arr = lambda E, dT: np.exp(-E*(1/(T-dT) - 1/T))
cold = (arr(1000, 10), arr(2000, 10))      # activation temperatures of Scholz (2013, thesis), Table 3.6
for n, f, dT in [("base", (1, 1), 0), ("both -20%", (.8, .8), 0), ("both +20%", (1.2, 1.2), 0), ("CO2 -20%", (.8, 1), 0),
                 ("CO2 +20%", (1.2, 1), 0), ("CH4 -20%", (1, .8), 0), ("CH4 +20%", (1, 1.2), 0), ("CH4 +50%", (1, 1.5), 0),
                 ("10 K colder, permeance only", cold, 0), ("10 K colder, permeance and fugacity", cold, 10)]:
    c, x, A = march(z, Q*np.array(f), 60e5, pp, phi_pr(T-dT, 60e5, z), phi_pr(T-dT, pp, z), spec)
    rows.append((n, f[0], f[1], 100*(A/A0-1), 100*c, 100*(1-c)*x[1]/.9))
print("base area, m2 per mol/s feed:", A0)
write("permeance_sensitivity.csv", "case,fCO2,fCH4,area_change_pct,stage_cut_pct,ch4_recovery_pct", rows)

# the same comparison at the area that meets the specification
for p in (30, 60, 80):
    ap = phi_pr(T, p*1e5, z); cr, xr, Ar = march(z, Q, p*1e5, pp, ap, b, spec); ci, xi, _ = march(z, Q, p*1e5, pp, one, one, area(Ar))
    print(f"{p} bar, area for 2 % CO2: stage cut {cr:.4f} -> {ci:.4f} ({100*(ci/cr-1):+.1f} %), retentate CO2 -> {100*xi[0]:.2f} %")

rows = []   # partial-pressure model using a permeance regressed on partial pressure at p_fit: Q_app = Q*phi(p_fit)
for pf in (1, 10, 30, 60):
    for po in (30, 60, 80):
        Af = march(z, Q, po*1e5, pp, phi_pr(T, po*1e5, z), b, spec)[2]
        Qa = Q*phi_pr(T, pf*1e5, z)      # last column: fugacity driving force on top of Q_app counts the non-ideality twice
        rows.append((pf, po, 100*(1 - march(z, Qa, po*1e5, pp, one, one, spec)[2]/Af), 100*(march(z, Qa, po*1e5, pp, phi_pr(T, po*1e5, z), b, spec)[2]/Af - 1)))
write("apparent_permeance.csv", "p_fit_bar,p_oper_bar,area_underprediction_pct,double_counting_overprediction_pct", rows)

# Local permeate problem. Same equation, two unknowns: t (scaled total flux) and y_i of the most permeable component
# (Shindo et al. 1985, Eq. 12), related by t = S_i (x_i/y_i - gamma). Newton is run without safeguards from the natural
# start of each form; the reference-component form is also solved inside its bracket [x_i, min(1, x_i/gamma)].
rng = np.random.default_rng(20261225); rows = []; N = 5000
for lo, hi in ((.01, .5), (.5, .9), (.9, .999)):
    ok = np.zeros(4)
    for _ in range(N):
        n = rng.integers(2, 7); x = rng.dirichlet(np.ones(n)); S = 10**(-3*rng.random(n)); g = rng.uniform(lo, hi)
        def fp(y):
            j = S*(x-g*y); return j/j.sum()
        good = lambda y: np.all(np.isfinite(y)) and np.all(y > -1e-10) and abs(y.sum()-1) < 1e-8 and np.abs(fp(y)-y).max() < 1e-6
        with np.errstate(all="ignore"):
            t = 0.
            for _i in range(200):
                q = S*x/(t+S*g); H = q.sum()-1
                if abs(H) < 1e-12: break
                t += H/(q/(t+S*g)).sum()
            ok[0] += good(S*x/(t+S*g))
            m = S.argmax(); s = S/S[m]; D = lambda u: g*(s-1) + x[m]/u
            u = x[m]
            for _i in range(200):
                G = (x*s/D(u)).sum()-1
                if abs(G) < 1e-12 or not np.isfinite(G): break
                u -= G/((x*s/D(u)**2).sum()*x[m]/u**2)
            ok[1] += good(x*s/D(u))
            u = brentq(lambda u: (x*s/D(u)).sum()-1, x[m]*(1-1e-12), min(1., x[m]/g), xtol=1e-15)
            ok[2] += good(x*s/D(u))
            y = x.copy()
            for _i in range(200): y = fp(y)
            ok[3] += good(y)
    rows.append((lo, hi, N, *(100*ok/N)))
write("local_solver_robustness.csv", "gamma_lo,gamma_hi,cases,newton_t_pct,newton_reference_component_pct,bracketed_reference_component_pct,substitution_pct", rows)
