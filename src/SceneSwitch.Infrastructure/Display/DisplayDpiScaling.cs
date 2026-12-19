namespace SceneSwitch.Infrastructure.Display;

/// <summary>
/// Converts between per-monitor DPI percentages and the relative scale indices exposed by
/// the internal <c>DISPLAYCONFIG_SOURCE_DPI_SCALE_GET/SET</c> device info packets.
/// </summary>
/// <remarks>
/// The Windows scale table is fixed: 100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500.
/// The driver reports (<c>minScaleRel</c>, <c>curScaleRel</c>, <c>maxScaleRel</c>) relative to the
/// recommended index, where <c>recommendedIdx = -minScaleRel</c> and <c>tableIdx = recommendedIdx + rel</c>.
/// </remarks>
public static class DisplayDpiScaling
{
    /// <summary>Supported Windows per-monitor DPI scale percentages in ascending index order.</summary>
    public static readonly IReadOnlyList<int> ScaleTable =
    [
        100, 125, 150, 175, 200, 225, 250, 300, 350, 400, 450, 500,
    ];

    /// <summary>Converts a DPI percentage into a scale table index. Throws when unsupported.</summary>
    public static int IndexFromPercent(int dpiPercent)
    {
        for (var i = 0; i < ScaleTable.Count; i++)
        {
            if (ScaleTable[i] == dpiPercent)
            {
                return i;
            }
        }

        throw new ArgumentOutOfRangeException(
            nameof(dpiPercent),
            dpiPercent,
            $"Unsupported DPI percentage {dpiPercent}; expected one of {string.Join(", ", ScaleTable)}.");
    }

    /// <summary>Converts a scale table index into a DPI percentage, clamped to the table bounds.</summary>
    public static int PercentFromIndex(int index)
    {
        if (index < 0)
        {
            return ScaleTable[0];
        }

        if (index >= ScaleTable.Count)
        {
            return ScaleTable[^1];
        }

        return ScaleTable[index];
    }

    /// <summary>Computes the current DPI percentage from driver-reported relative indices.</summary>
    public static int PercentFromRelative(int minScaleRel, int curScaleRel)
    {
        var recommendedIdx = -minScaleRel;
        return PercentFromIndex(recommendedIdx + curScaleRel);
    }

    /// <summary>Computes the recommended DPI percentage from the driver-reported minimum relative index.</summary>
    public static int RecommendedPercentFromRelative(int minScaleRel) =>
        PercentFromIndex(-minScaleRel);

    /// <summary>
    /// Computes the <c>scaleRel</c> value for <c>DISPLAYCONFIG_SOURCE_DPI_SCALE_SET</c>:
    /// <c>targetIdx - recommendedIdx</c> where <c>recommendedIdx = -minScaleRel</c>.
    /// Validates that the resulting relative value lies within <c>[minScaleRel, maxScaleRel]</c>.
    /// </summary>
    public static int ScaleRelFromPercent(int minScaleRel, int maxScaleRel, int dpiPercent)
    {
        var targetIdx = IndexFromPercent(dpiPercent);
        var recommendedIdx = -minScaleRel;
        var scaleRel = targetIdx - recommendedIdx;
        if (scaleRel < minScaleRel || scaleRel > maxScaleRel)
        {
            throw new ArgumentOutOfRangeException(
                nameof(dpiPercent),
                dpiPercent,
                $"DPI percentage {dpiPercent} (scaleRel {scaleRel}) is outside the driver range [{minScaleRel}, {maxScaleRel}].");
        }

        return scaleRel;
    }
}
