// Test adapter for the IGH_DataAccess calls SLG actually makes. DispatchProxy
// loses the IGH_Goo constraint on GH_Structure<T> on some .NET runtimes.
using System;
using System.Collections;
using System.Collections.Generic;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Data;
using Grasshopper.Kernel.Types;

public sealed class SolverAccess : IGH_DataAccess
{
    readonly GH_Component block;
    readonly string module;
    public readonly Dictionary<int, GH_Structure<IGH_Goo>> Published = new();

    public SolverAccess(GH_Component block, string module)
    {
        this.block = block;
        this.module = module;
        foreach (var output in block.Params.Output) output.ClearData();
    }

    public static GH_Structure<IGH_Goo> Rows(int index, double[] values)
    {
        var tree = new GH_Structure<IGH_Goo>();
        foreach (var n in values) tree.Append(new GH_Number(n), new GH_Path(2, index));
        tree.EnsurePath(new GH_Path(9, 1));
        return tree;
    }

    public bool GetData<T>(int i, ref T value)
    {
        if (block.Params.Input[i].NickName != "lib") throw new NotSupportedException();
        value = (T)(object)module;
        return module.Length > 0;
    }

    public bool GetDataTree<T>(int i, out GH_Structure<T> tree) where T : IGH_Goo
    {
        var input = block.Params.Input[i];
        var source = input.SourceCount == 0 ? input : input.Sources[0];
        tree = (GH_Structure<T>)source.VolatileData;
        return tree.PathCount > 0;
    }

    public bool SetDataTree(int i, IGH_Structure value)
    {
        Published.Add(i, (GH_Structure<IGH_Goo>)value);
        return block.Params.Output[i].AddVolatileDataTree(value);
    }

    public int Iteration => 0;
    public void IncrementIteration() => throw new NotSupportedException();
    public void DisableGapLogic() => throw new NotSupportedException();
    public void DisableGapLogic(int i) => throw new NotSupportedException();
    public GH_Path ParameterTargetPath(int i) => throw new NotSupportedException();
    public int ParameterTargetIndex(int i) => throw new NotSupportedException();
    public void AbortComponentSolution() => throw new NotSupportedException();
    public List<T> Util_RemoveNullRefs<T>(List<T> x) => throw new NotSupportedException();
    public int Util_CountNullRefs<T>(List<T> x) => throw new NotSupportedException();
    public int Util_CountNonNullRefs<T>(List<T> x) => throw new NotSupportedException();
    public bool Util_EnsureNonNullCount<T>(List<T> x, int n) => throw new NotSupportedException();
    public int Util_FirstNonNullItem<T>(List<T> x) => throw new NotSupportedException();
    public bool SetData(int i, object x) => throw new NotSupportedException();
    public bool SetData(int i, object x, int j) => throw new NotSupportedException();
    public bool SetData(string s, object x) => throw new NotSupportedException();
    public bool SetDataList(int i, IEnumerable x) => throw new NotSupportedException();
    public bool SetDataList(int i, IEnumerable x, int j) => throw new NotSupportedException();
    public bool SetDataList(string s, IEnumerable x) => throw new NotSupportedException();
    public bool SetDataTree(int i, IGH_DataTree x) => throw new NotSupportedException();
    public bool BlitData<Q>(int i, GH_Structure<Q> x, bool b) where Q : IGH_Goo => throw new NotSupportedException();
    public bool GetData<T>(string s, ref T x) => throw new NotSupportedException();
    public bool GetDataList<T>(int i, List<T> x) => throw new NotSupportedException();
    public bool GetDataList<T>(string s, List<T> x) => throw new NotSupportedException();
    public bool GetDataTree<T>(string s, out GH_Structure<T> x) where T : IGH_Goo => throw new NotSupportedException();
}
