// The Steam (Mono) side of the calls whose shape differs between the editions. Il2Cpp/Edition.Il2Cpp.cs has the same names.
using System.Collections.Generic;
using System.Linq;

namespace CheatsNetTest
{
    internal static class Edition
    {
        /// <summary>A game list as a sequence for LINQ (a plain List here, an Il2CppSystem one on Game Pass).</summary>
        internal static IEnumerable<T> Seq<T>(List<T> l) => l ?? Enumerable.Empty<T>();
    }
}
