using System.Collections.Generic;
using System.Windows.Media;

namespace TriView.Word
{
    sealed partial class WordDocument
    {
        /// <summary>A formula as pieces that go into a line like words.</summary>
        List<InlineObject> MathObjects(El m, RunProps bas, Color? ground, bool display, double width)
        {
            return Formula.Make(m, StyleOf(bas, ground), display, width, delegate(El r, RunStyle around)
            {
                El rPr = r.K("w:rPr"); if (rPr == null) return around;
                RunProps p = bas.Clone(); ApplyCharStyle(p, rPr); p.Apply(rPr); return StyleOf(p, ground);
            });
        }
    }
}
