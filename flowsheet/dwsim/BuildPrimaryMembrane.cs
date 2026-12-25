// Builds and solves the primary membrane of the paper case study in DWSIM through its automation API.
// Compiled and run by build.ps1.
using System; using System.Linq; using System.Collections.Generic; using System.Reflection; using System.Diagnostics; using System.IO;
using DWSIM.Interfaces; using DWSIM.Interfaces.Enums.GraphicObjects; using DWSIM.Thermodynamics.Streams; using DWSIM.UnitOperations.UnitOperations;
public static class Demo {
  static object P(object col, string name) { return ((CapeOpen.ICapeCollection)col).Item(name); }
  static void Set(object couo, string n, object v) { ((CapeOpen.ICapeParameter)P(((CapeOpen.ICapeUtilities)couo).parameters, n)).value = v; }
  static object Get(object couo, string n) { return ((CapeOpen.ICapeParameter)P(((CapeOpen.ICapeUtilities)couo).parameters, n)).value; }
  public static void Run(string outFile) {
    var a = new DWSIM.Automation.Automation3(); var f = a.CreateFlowsheet();
    f.AddCompound("Carbon dioxide"); f.AddCompound("Methane"); f.CreateAndAddPropertyPackage("Peng-Robinson (PR)");
    var feed = (MaterialStream)f.AddObject(ObjectType.MaterialStream, 60, 150, "FEED");
    var ret = (MaterialStream)f.AddObject(ObjectType.MaterialStream, 420, 90, "RETENTATE");
    var per = (MaterialStream)f.AddObject(ObjectType.MaterialStream, 420, 230, "PERMEATE");
    feed.SetTemperature(313.78613128662107); feed.SetPressure(60e5); feed.SetMolarFlow(153.2492439849311); feed.SetOverallComposition(new double[]{0.092705521378896052,0.90729447862110424});
    var g = new DWSIM.Drawing.SkiaSharp.GraphicObjects.Shapes.CAPEOPENGraphic(230, 140, 60, 60); g.Tag = "MEMBRANE"; g.Name = "CO-" + Guid.NewGuid().ToString();
    var u = new CapeOpenUO(); u.Name = g.Name; u.GraphicObject = g; g.Owner = u; u.SetFlowsheet(f);
    u._seluo = new DWSIM.UnitOperations.UnitOperations.Auxiliary.CapeOpen.CapeOpenUnitOpInfo { TypeName = "Membrane.MembraneUnitOperation.1", Name = "Membrane (Gas Permeation, Cross-Flow)" };
    typeof(CapeOpenUO).GetMethod("Instantiate", BindingFlags.Instance|BindingFlags.NonPublic).Invoke(u, new object[]{false});
    ((DWSIM.Drawing.SkiaSharp.GraphicsSurface)f.GetSurface()).DrawingObjects.Add(g); f.GraphicObjects.Add(g.Name, g); f.SimulationObjects.Add(g.Name, u);
    Console.WriteLine("in {0} out {1}", g.InputConnectors.Count, g.OutputConnectors.Count);
    f.ConnectObjects(feed.GraphicObject, g, 0, 0); f.ConnectObjects(g, ret.GraphicObject, 0, 0); f.ConnectObjects(g, per.GraphicObject, 1, 0);
    var c = u.GetCAPEOPENObject(); Console.WriteLine("COM object: " + System.Runtime.InteropServices.Marshal.IsComObject(c));
    var col = (CapeOpen.ICapeCollection)((CapeOpen.ICapeUtilities)c).parameters;
    // first solve attempt creates the permeance parameters
    foreach (var e in a.CalculateFlowsheet4(f)) Console.WriteLine("first pass: " + e.Message.Split('\n')[0]);
    Set(c,"PermeatePressure",2e5); Set(c,"MembraneArea",2230.90625); Set(c,"SpecMode","Area"); Set(c,"FlowPattern","CrossFlow");
    Set(c,"Permeance_Carbon dioxide",100*3.348e-10); Set(c,"Permeance_Methane",5*3.348e-10);
    foreach (var mode in new[]{"PartialPressure","Fugacity"}) {
      Set(c,"DrivingForce",mode); Set(c,"EnergyMode","Adiabatic");
      foreach (var e in a.CalculateFlowsheet4(f)) Console.WriteLine("ERR: " + e.Message.Split('\n')[0]);
      Console.WriteLine("== {0} readback {1} area {2} cut {3}", mode, Get(c,"DrivingForce"), Get(c,"MembraneArea"), Get(c,"StageCut"));
      foreach (var m in new[]{feed,ret,per}) { var z = m.GetOverallComposition(); Console.WriteLine("  {0,-10} T={1:F2} P={2:F0} n={3:F3} xCO2={4:F5} xCH4={5:F5}", m.GraphicObject.Tag, m.GetTemperature(), m.GetPressure(), m.GetMolarFlow(), z[0], z[1]); }
    }
    foreach (var em in new[]{"Isothermal","Adiabatic"}) { Set(c,"EnergyMode",em); var t = new List<double>(); for (int k=0;k<9;k++){ var sw=Stopwatch.StartNew(); ((CapeOpen.ICapeUnit)c).Calculate(); t.Add(sw.Elapsed.TotalMilliseconds);} t.Sort(); Console.WriteLine("unit Calculate() in DWSIM, {1}, median ms: {0:F1}", t[4], em); }
    var lg = System.Diagnostics.Process.GetCurrentProcess().Modules.Cast<ProcessModule>().Where(m => m.ModuleName.StartsWith("Membrane")).Select(m => m.FileName); Console.WriteLine(string.Join("; ", lg));
    f.CalculateFlowsheetSafe(a); a.SaveFlowsheet(f, outFile, true); Console.WriteLine("saved " + new FileInfo(outFile).Length);
    try { var bmp = new SkiaSharp.SKBitmap(1100, 620); using (var cv = new SkiaSharp.SKCanvas(bmp)) { cv.Clear(SkiaSharp.SKColors.White); cv.Scale(2f); ((DWSIM.Drawing.SkiaSharp.GraphicsSurface)f.GetSurface()).UpdateCanvas(cv); } using (var im = SkiaSharp.SKImage.FromBitmap(bmp)) using (var da = im.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100)) File.WriteAllBytes(outFile + ".png", da.ToArray()); Console.WriteLine("png ok"); } catch (Exception ex) { Console.WriteLine("png: " + ex.Message); }
  }
  static void CalculateFlowsheetSafe(this IFlowsheet f, DWSIM.Automation.Automation3 a) { foreach (var e in a.CalculateFlowsheet4(f)) Console.WriteLine("ERR: " + e.Message); }
}
