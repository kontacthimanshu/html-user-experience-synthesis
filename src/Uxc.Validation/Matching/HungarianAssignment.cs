namespace Uxc.Validation.Matching;

/// <summary>
/// Minimum-cost assignment on a square cost matrix (Kuhn–Munkres with potentials, O(n³)). Deterministic: ties are
/// broken by the lowest column index, so the same matrix always gives the same assignment.
/// </summary>
public static class HungarianAssignment
{
    /// <summary>Returns, for each row, the column assigned to it.</summary>
    /// <param name="cost">A square matrix of finite costs.</param>
    public static int[] Solve(double[,] cost)
    {
        ArgumentNullException.ThrowIfNull(cost);
        int n = cost.GetLength(0);
        if (n != cost.GetLength(1))
        {
            throw new ArgumentException("The cost matrix must be square.", nameof(cost));
        }

        // 1-based arrays as in the classic formulation; index 0 is the virtual start column.
        double[] u = new double[n + 1], v = new double[n + 1], minv = new double[n + 1];
        int[] p = new int[n + 1], way = new int[n + 1];
        bool[] used = new bool[n + 1];
        for (int i = 1; i <= n; i++)
        {
            p[0] = i;
            int j0 = 0;
            Array.Fill(minv, double.PositiveInfinity);
            Array.Clear(used);
            do
            {
                used[j0] = true;
                int i0 = p[j0], j1 = 0;
                double delta = double.PositiveInfinity;
                for (int j = 1; j <= n; j++)
                {
                    if (used[j])
                    {
                        continue;
                    }

                    double reduced = cost[i0 - 1, j - 1] - u[i0] - v[j];
                    if (reduced < minv[j])
                    {
                        minv[j] = reduced;
                        way[j] = j0;
                    }

                    if (minv[j] < delta)
                    {
                        delta = minv[j];
                        j1 = j;
                    }
                }

                for (int j = 0; j <= n; j++)
                {
                    if (used[j])
                    {
                        u[p[j]] += delta;
                        v[j] -= delta;
                    }
                    else
                    {
                        minv[j] -= delta;
                    }
                }

                j0 = j1;
            }
            while (p[j0] != 0);

            do
            {
                int j1 = way[j0];
                p[j0] = p[j1];
                j0 = j1;
            }
            while (j0 != 0);
        }

        int[] columnOfRow = new int[n];
        for (int j = 1; j <= n; j++)
        {
            columnOfRow[p[j] - 1] = j - 1;
        }

        return columnOfRow;
    }
}
