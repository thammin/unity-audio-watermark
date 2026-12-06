using UnityEngine;
using UnityEngine.UIElements;

/// <summary>
/// Min/max waveform drawn with Painter2D. The stroke uses the element's USS <c>color</c>.
/// </summary>
[UxmlElement]
public partial class Waveform : VisualElement
{
    private const int Columns = 512;

    private float[] minimums = new float[0];
    private float[] maximums = new float[0];

    public Waveform()
    {
        generateVisualContent += Draw;
    }

    public void SetSamples(float[] samples)
    {
        minimums = new float[Columns];
        maximums = new float[Columns];

        for (var column = 0; column < Columns; column++)
        {
            var start = (int)((long)samples.Length * column / Columns);
            var end = (int)((long)samples.Length * (column + 1) / Columns);
            for (var i = start; i < end; i++)
            {
                minimums[column] = Mathf.Min(minimums[column], samples[i]);
                maximums[column] = Mathf.Max(maximums[column], samples[i]);
            }
        }

        MarkDirtyRepaint();
    }

    private void Draw(MeshGenerationContext context)
    {
        var painter = context.painter2D;
        var middle = contentRect.height / 2;
        var columnWidth = contentRect.width / Columns;

        painter.strokeColor = resolvedStyle.color;
        painter.lineWidth = Mathf.Max(1, columnWidth);
        painter.BeginPath();
        for (var column = 0; column < minimums.Length; column++)
        {
            var x = (column + 0.5f) * columnWidth;
            painter.MoveTo(new Vector2(x, middle - maximums[column] * middle - 0.5f));
            painter.LineTo(new Vector2(x, middle - minimums[column] * middle + 0.5f));
        }
        painter.Stroke();
    }
}
