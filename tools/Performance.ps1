# Warm Release microbenchmarks. Run in a fresh PowerShell 7 session on Windows.
# The measurement loop is compiled C# so PowerShell dispatch stays outside it.
param([string]$Rhino='C:/Program Files/Rhino 8')
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Windows.Forms
$root="$PSScriptRoot/.."
$gh="$rhino/Plug-ins/Grasshopper"
$bin="$root/Grasshopper/bin/Release/net8.0"
$refs=@("$rhino/System/RhinoCommon.dll","$gh/GH_IO.dll","$gh/Grasshopper.dll","$rhino/System/Eto.dll","$bin/Slg.Core.dll","$bin/Slg.Grasshopper.gha")
foreach ($f in $refs) {[void][Reflection.Assembly]::LoadFrom($f)}
$code=[IO.File]::ReadAllText("$root/tools/SolverAccess.cs")+@"
public static class Bench {
 static void Measure(string title, Action action,int n=200){
    for(int i=0;i<40;i++)action();
    double[] times=new double[9]; long bytes=0;
    for(int r=0;r<9;r++){
        long a=GC.GetAllocatedBytesForCurrentThread();
        long t=System.Diagnostics.Stopwatch.GetTimestamp();
        for(int i=0;i<n;i++)action();
        times[r]=System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMicroseconds/n;
        bytes+=GC.GetAllocatedBytesForCurrentThread()-a;
    }
    Array.Sort(times);
    Console.WriteLine("{0}: {1:F2} us, {2} B/op",title,times[4],bytes/(9*n));
 }
 static Slg.BlockComponent Make(string src){
    var b=new Slg.BlockComponent();
    b.CreateAttributes();
    typeof(Slg.BlockComponent).GetMethod("ApplySource",(System.Reflection.BindingFlags)36).Invoke(b,new object[]{src});
    b.Attributes.Pivot=new System.Drawing.PointF(200,150);
    b.Attributes.PerformLayout();
    return b;
 }
 public static void Run(string face,string helix){
    var lib=Slg.Geometry.Library(1000);
    var lamp=Slg.Script.Compile(helix);
    var inputs=new Dictionary<string,object>{{"layers",28d},{"twist",155d},{"waist",35d}};
    Measure("Helix compile",()=>Slg.Script.Compile(helix),50);
    Measure("Helix run unchanged",()=>lamp.RunOutputs(inputs,lib),30);
    int tick=0;
    Measure("Helix run changing twist",()=>{
        inputs["twist"]=(double)(tick++ % 270);
        lamp.RunOutputs(inputs,lib);
    },30);
    var s=Slg.Script.Compile("width * 2");
    var values=new Dictionary<string,object>{{"width",42d}};
    Measure("Library",()=>Slg.Geometry.Library(1000));
    Measure("Scalar, request library each run",()=>s.Run(values,Slg.Geometry.Library(1000)));
    Measure("Scalar, reused library",()=>s.Run(values,lib));
    var typed=Slg.Script.Compile("in { width: Number }; width * 2");
    Measure("Typed scalar, reused library",()=>typed.Run(values,lib));
    values["width"]=Array.ConvertAll(new double[1000],x=>(object)x);
    Measure("Typed list 1000",()=>typed.Run(values,lib),20);
    Measure("Untyped list 1000",()=>s.Run(values,lib),20);
    Measure("Member suggestions",()=>Slg.Editing.Complete(face+"\nordered."),40);
    var lookup=Slg.Script.Compile("branch(data, [0,0])");
    var parent=Slg.Script.Compile("parent_branch(data, [0,0])");
    foreach(int size in new[]{10,100,1000}){
        var branches=new List<KeyValuePair<string,object[]>>();
        for(int i=0;i<size;i++)branches.Add(new KeyValuePair<string,object[]>("0;"+i,new object[]{1d}));
        var input=new Dictionary<string,object>{{"data",new Slg.Tree(branches)}};
        Measure("One branch lookup in "+size,()=>lookup.Run(input,lib),15);
        Measure("One parent_branch exact hit in "+size,()=>parent.Run(input,lib),15);
    }
    var b=Make("42 * 2");
    var solve=typeof(Slg.BlockComponent).GetMethod("SolveAtScale",(System.Reflection.BindingFlags)36).CreateDelegate<Action<IGH_DataAccess,double>>(b);
    Measure("GH solve with adapter",()=>solve(new SolverAccess(b,""),1000));
    using var canvas=new Grasshopper.GUI.Canvas.GH_Canvas();
    using var bitmap=new System.Drawing.Bitmap(1400,1000);
    using var g=System.Drawing.Graphics.FromImage(bitmap);
    g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
    g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
    foreach(var block in new[]{Make("width * 2"),Make(face)}) {
        var attr=block.Attributes;
        var render=attr.GetType().GetMethod("Render",(System.Reflection.BindingFlags)36).CreateDelegate<Action<Grasshopper.GUI.Canvas.GH_Canvas,System.Drawing.Graphics,Grasshopper.GUI.Canvas.GH_CanvasChannel>>(attr);
        foreach(float z in new[]{0.25f,1f}){
            canvas.Viewport.set_Zoom(false,z);
            canvas.Viewport.ComputeProjection();
            g.ResetTransform();g.ScaleTransform(z,z);
            Measure("Paint "+block.Params.Input.Count+" inputs incl lib @"+z,()=>render(canvas,g,Grasshopper.GUI.Canvas.GH_CanvasChannel.Objects),40);
        }
    }
    var panel=Make(face);
    using var editor=(System.Windows.Forms.Form)typeof(Slg.BlockComponent).GetMethod("CreateEditor",(System.Reflection.BindingFlags)36).Invoke(panel,null);
    editor.TopLevel=false;
    editor.Show();
    var validate=editor.GetType().GetMethod("ValidateCode",(System.Reflection.BindingFlags)36).CreateDelegate<Func<bool>>(editor);
    if(!validate())throw new Exception("Invalid sample");
    Measure("Editor validation only",()=>validate(),30);
    var grid=new List<Action<Grasshopper.GUI.Canvas.GH_Canvas,System.Drawing.Graphics,Grasshopper.GUI.Canvas.GH_CanvasChannel>>();
    for(int i=0;i<100;i++){
        var attr=Make("width * 2").Attributes;
        attr.Pivot=new System.Drawing.PointF(200+420*(i%10),150+260*(i/10));
        attr.ExpireLayout();attr.PerformLayout();
        grid.Add(attr.GetType().GetMethod("Render",(System.Reflection.BindingFlags)36).CreateDelegate<Action<Grasshopper.GUI.Canvas.GH_Canvas,System.Drawing.Graphics,Grasshopper.GUI.Canvas.GH_CanvasChannel>>(attr));
    }
    canvas.Viewport.set_Zoom(false,0.25f);canvas.Viewport.ComputeProjection();
    g.ResetTransform();g.ScaleTransform(0.25f,0.25f);
    Measure("100 small panels at 25 percent",()=>{foreach(var draw in grid)draw(canvas,g,Grasshopper.GUI.Canvas.GH_CanvasChannel.Objects);g.Flush();},5);
    var cohort=new Slg.BlockComponent[500];
    long start=GC.GetTotalMemory(true);
    for(int i=0;i<cohort.Length;i++)cohort[i]=Make("width * 2");
    long mem=GC.GetTotalMemory(true)-start;
    Console.WriteLine("Managed heap delta per unsolved panel: {0} B",mem/cohort.Length);
    GC.KeepAlive(cohort);
 }
}
"@
Add-Type -TypeDefinition $code -CompilerOptions @('/optimize+','/nowarn:1701,1702') -ReferencedAssemblies ($refs + (Get-ChildItem "$PSHOME/ref/*.dll").FullName + @([Drawing.Graphics].Assembly.Location,[Windows.Forms.Control].Assembly.Location,[Windows.Forms.Keys].Assembly.Location,"$PSHOME/System.Windows.Forms.Primitives.dll","$PSHOME/System.Private.Windows.Core.dll","$PSHOME/System.Private.Windows.GdiPlus.dll"))
[Bench]::Run([IO.File]::ReadAllText("$root/examples/face-picker.slg"),[IO.File]::ReadAllText("$root/examples/helix.slg"))
