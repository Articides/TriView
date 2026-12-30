using System;
using System.Collections.Generic;

namespace TriView
{
    /// <summary>Entry of the table of contents.</summary>
    sealed class OutlineItem
    {
        public string Title = ""; public LinkTarget Target; public bool Open;
        public readonly List<OutlineItem> Children = new List<OutlineItem>();
    }

    /// <summary>Where a link leads: a place in the document or an address outside of it.</summary>
    sealed class LinkTarget
    {
        public int Page = -1; public double X = double.NaN, Y = double.NaN;      // page position in DIP
        public string Uri;
    }

    sealed class LinkArea { public double X, Y, W, H; public LinkTarget Target; public string Tip; }

    struct PageSize { public double W, H; public PageSize(double w, double h) { W = w; H = h; } }

    /// <summary>
    /// A document that can be shown. All measures are device independent pixels (1/96 inch).
    /// Members may be called from a background thread, but only from one at a time.
    /// </summary>
    abstract class Document : IDisposable
    {
        public string Path = "", Title = "", Kind = "";
        /// <summary>Things worth telling the user, for example that the file is damaged.</summary>
        public readonly List<string> Notes = new List<string>();
        public abstract int PageCount { get; }
        public abstract PageSize GetPageSize(int page);
        /// <summary>The page as a drawing for any size, or null when the document renders pixels itself.</summary>
        public virtual System.Windows.Media.Drawing GetDrawing(int page) { return null; }
        public virtual string GetPageLabel(int page) { return (page + 1).ToString(); }
        public virtual List<OutlineItem> Outline { get { return new List<OutlineItem>(); } }
        public abstract TextPage GetText(int page);
        public virtual List<LinkArea> GetLinks(int page) { return new List<LinkArea>(); }
        /// <summary>Speaker notes of a slide, or null.</summary>
        public virtual string GetNotes(int page) { return null; }
        public virtual void Dispose() { }
    }
}
