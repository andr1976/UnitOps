"""Independent counter-current reference values for src/MembraneCore.Tests/PlugFlowReferenceTests.cs.
Shooting on the outlet composition with an adaptive LSODA integration in the permeate flow; shares no code
with MembraneCore. Needs numpy and scipy."""
import numpy as np
from scipy.integrate import solve_ivp
from scipy.optimize import brentq,fsolve
def loc(x,S,g): t=brentq(lambda t:(S*x/(t+S*g)).sum()-1,0,(S*x).sum(),xtol=1e-16); return S*x/(t+S*g)
def back(xo,th,S,g):
    V0=1e-7
    def f(V,s):
        r=s[:-1]; v=r-(1-th)*xo; y=np.clip(v,0,None)/v.sum() if V>2e-7 else loc(xo,S,g); J=np.maximum(S*(r/r.sum()-g*y),0); return np.r_[J/J.sum(),1/J.sum()]
    y0=loc(xo,S,g); r0=(1-th)*xo+V0*y0
    s=solve_ivp(f,(V0,th),np.r_[r0,0.],method='LSODA',rtol=1e-10,atol=1e-13); return s.y[:,-1]
def cut(z,S,g,th,guess):
    z=np.array(z);n=len(z)
    X=lambda w:(lambda e:e/e.sum())(np.exp(np.r_[w,0]))
    G=lambda w:(lambda r:np.log(r[:-2]/r[-2])-np.log(z[:-1]/z[-1]))(back(X(w),th,S,g))
    w,info,ok,msg=fsolve(G,np.log(np.array(guess[:-1])/guess[-1]),xtol=1e-11,full_output=True)
    xo=X(w); r=back(xo,th,S,g); return ok,abs(info['fvec']).max(),xo,(z-(1-th)*xo)/th,r[-1]
def area(z,S,g,L,lo,hi,guess):
    st={'g':guess}
    def h(th): o=cut(z,S,g,th,st['g']); st['g']=o[2]; return o[4]-L
    th=brentq(h,lo,hi,xtol=1e-10); return th,cut(z,S,g,th,st['g'])
G=np.array([28.5,10.1,9.2])/28.5
for F,lo,hi in ((21.1,.45,.6),(46.5,.15,.3)):
    print('glass',F,area([.397,.304,.299],G,101/175,28.5e-12/1.4e-3*175e3*151e-4/(F*1e-6),lo,hi,[.3,.35,.35]))
C=np.array([1,.05])
for pp,lo,hi in ((6,.15,.2),(15,.1,.16),(20,.08,.14),(30,.03,.1)):
    print('co2',pp,area([.1,.9],C,pp/60,3e-8*60e5*14,lo,hi,[.05,.95]))
D=np.array([3.89,.311,.144])/3.89
r90=lambda th:(lambda o:o[3][0]*th/.2-.9)(cut([.2,.07,.73],D,.12,th,[.03,.05,.92]))
th=brentq(r90,.25,.36); print('dias 90%',th,cut([.2,.07,.73],D,.12,th,[.03,.05,.92]))
