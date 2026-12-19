// The Game Pass (IL2CPP) side of the calls whose shape differs between the editions. Mono/Edition.Mono.cs has the same names.
using System.Collections.Generic;

namespace CheatsNetTest
{
    internal static class Edition
    {
        /// <summary>A game list as a sequence for LINQ (an Il2CppSystem list here, a plain List on Steam).</summary>
        internal static IEnumerable<T> Seq<T>(Il2CppSystem.Collections.Generic.List<T> l)
        {
            if (l == null) yield break;
            foreach (var x in l) yield return x;
        }
    }
}
