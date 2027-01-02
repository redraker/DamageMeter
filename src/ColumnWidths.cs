using System;
using System.Linq;

namespace DamageMeter;

internal static class ColumnWidths
{
    public static float[] Fit(float total, float[]? saved, int[] weights)
    {
        int n = weights.Length;
        float[] result = new float[n];
        bool valid = saved != null && saved.Length == n && saved.All(x => float.IsFinite(x) && x > 0);
        for (int i = 0; i < n; i++) result[i] = valid ? saved![i] : weights[i];
        float scale = total / result.Sum();
        float spare = 0, needed = 0;
        for (int i = 0; i < n; ++i)
        {
            result[i] *= scale;
            float extra = result[i] - Min(i);
            if (extra > 0) spare += extra; else needed -= extra;
        }
        for (int i = 0; i < n; i++)
            result[i] = Min(i) + Math.Max(0, result[i] - Min(i)) * Math.Max(0, 1 - needed / Math.Max(1, spare));
        return result;
    }

    private static float Min(int index) => index == 0 ? 24f : index == 1 ? 36f : 20f;

    public static void Move(float[] widths, int index, float delta)
    {
        if (index < 0 || index >= widths.Length - 1) return;
        float clamped = Math.Clamp(delta, Min(index) - widths[index], widths[index + 1] - Min(index + 1));
        widths[index] += clamped;
        widths[index + 1] -= clamped;
    }
}
