using System;

namespace TriView
{
    /// <summary>
    /// A damaged picture or an unknown object must not stop the rest of a document from being shown.
    /// Errors that are passed over for that reason are reported here, so that the tests can see them.
    /// </summary>
    static class Fault
    {
        public static Action<Exception> Seen;
        public static void Note(Exception x) { Action<Exception> s = Seen; if (s != null) s(x); }
    }
}
