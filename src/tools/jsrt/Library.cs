// The global object and its functions.
using System;
using sevmciltcore;

namespace Js
{
    public static unsafe partial class Rt
    {
        /* ---- Definitions --------------------------------------------------- */

        private static void Method(ulong target, string name, void* code, int parameters) =>
            Method(target, Atom(name), code, parameters);
        private static void Method(ulong target, ulong name, void* code, int parameters)
        {
            ulong f = Of(NewSimple(name, (ulong)code, parameters));
            Append(AsObj(target << 32), name, Attr.Hidden, f);
        }
        private static void RawMethod(ulong target, string name, void* code, int parameters)
        {
            ulong key = Atom(name);
            Append(AsObj(target << 32), key, Attr.Hidden, Of(NewRaw(key, (ulong)code, parameters)));
        }

        private static void CreateLibrary()
        {
            Global = Of(NewObject());
        }
    }
}
