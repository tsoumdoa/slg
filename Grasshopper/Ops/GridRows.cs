using Rhino.Geometry;

namespace Slg;

/// <summary>Reads grids of points from a tree with one row per branch, as they usually arrive on a wire.</summary>
internal static class GridRows
{
    /// <summary>Make something from every grid. The last index that differs between the paths counts the rows, and
    /// the indices before it tell grids apart. Several grids give a tree with one branch for each.</summary>
    internal static Value Each(Tree tree, string name, Func<Point3d[][], object> make)
    {
        var branches = tree.Branches.Select(branch => (Path: branch.Key.Split(';'), Row: Array.ConvertAll(branch.Value, item => item is Point3d point ? point
            : throw new ArgumentException($"{name} needs points. Branch {{{branch.Key}}} holds something else.")))).ToArray();
        int shared = branches.Length == 0 ? 0 : branches.Min(b => b.Path.Length);
        int counter = Enumerable.Range(0, shared).LastOrDefault(k => Array.Exists(branches, b => b.Path[k] != branches[0].Path[k]));
        var grids = branches.GroupBy(b => string.Join(';', b.Path.Take(counter)), b => b.Row).ToArray();
        return new(grids.Length <= 1 ? make([.. branches.Select(b => b.Row)])
            : new Tree(grids.Select(grid => KeyValuePair.Create(grid.Key, new[] { make([.. grid]) }))));
    }
}
