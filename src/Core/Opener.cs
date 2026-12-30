using System;

namespace TriView
{
    /// <summary>Finds out what a file is by its contents and opens it with the right engine.</summary>
    static class Opener
    {
        /// <param name="password">Asked for the password of a protected file; the argument is true after a wrong one. Returns null to give up.</param>
        public static Document Open(byte[] data, Func<bool, string> password, Action<double> progress, Func<bool> cancelled)
        {
            if (data.Length == 0) throw new DocumentException("This file is empty.");
            if (data.Length > 3 && data[0] == 'P' && data[1] == 'K') return Office(data, progress, cancelled);
            if (data.Length > 8 && data[0] == 0xD0 && data[1] == 0xCF && data[2] == 0x11 && data[3] == 0xE0)
            {
                OfficeLock l = OfficeLock.Find(data); if (l == null) throw new DocumentException("This file has the old format of Office 97 to 2003 (.doc, .ppt). TriView opens the newer formats .docx and .pptx; save the file in one of these first.");
                return Office(Unlock(password, w => l.Open(w, cancelled)), progress, cancelled);
            }
            if (IsPdf(data)) return Unlock(password, w => new Pdf.PdfDocument(data, w));
            if (data.Length > 5 && data[0] == '{' && data[1] == '\\' && data[2] == 'r' && data[3] == 't' && data[4] == 'f') throw new DocumentException("This is a rich text file (RTF), not a Word document.");
            throw new DocumentException("This file is neither a PDF nor a Word document (.docx) nor a PowerPoint presentation (.pptx).");
        }

        /// <summary>Tries without a password first, then asks for one until it fits or the person gives up.</summary>
        static T Unlock<T>(Func<bool, string> password, Func<string, T> open)
        {
            string word = null;
            while (true) { try { return open(word); } catch (PasswordException) { if (password == null) throw; string next = password(word != null); if (next == null) throw; word = next; } }
        }

        static bool IsPdf(byte[] d)
        {
            for (int i = 0; i + 4 < Math.Min(d.Length, 4096); i++) if (d[i] == '%' && d[i + 1] == 'P' && d[i + 2] == 'D' && d[i + 3] == 'F') return true;
            return false;
        }

        static Document Office(byte[] data, Action<double> progress, Func<bool> cancelled)
        {
            Package pkg; try { pkg = new Package(data); } catch (Exception x) { if (x is OutOfMemoryException || x is DocumentException) throw; throw new DocumentException("This file is damaged and cannot be opened."); }
            string main = pkg.MainPart(); El root = null; if (main != null) { try { root = pkg.Xml(main); } catch (System.Xml.XmlException) { throw new DocumentException("This file is damaged and cannot be opened."); } }
            if (root != null)
            {
                if (root.Name == "w:document") return new Word.WordDocument(pkg, progress, cancelled); if (root.Name == "p:presentation") return new Slides.PresentationDocument(pkg);
                if (root.Name.EndsWith("workbook", StringComparison.Ordinal)) throw new DocumentException("This is an Excel workbook. TriView opens PDF, Word and PowerPoint files.");
            }
            if (pkg.Has("mimetype")) throw new DocumentException("This file belongs to another program, for example OpenOffice. TriView opens PDF, Word and PowerPoint files.");
            throw new DocumentException(main == null ? "This is a ZIP archive but not a Word document or a PowerPoint presentation." : "This file is damaged and cannot be opened.");
        }
    }
}
