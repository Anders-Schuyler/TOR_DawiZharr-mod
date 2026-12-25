// TOR_DawiZharr, a Mount & Blade II: Bannerlord submod for The Old Realms.
// Copyright (C) 2026 Anders Schuyler. Licensed under the GNU General Public License v3.0 (see LICENSE).

using System;

namespace TOR_DawiZharr
{
    /// <summary>
    /// Finds a private member of TOR or the game for a static field. AccessTools.FieldRefAccess throws when the member is gone, and a
    /// static field whose initialiser throws takes its whole class down for the session, wherever the class is next touched: a patch on
    /// every trade or every standing point then crashes the game (design review 2026-12-24). This logs the loss and returns null;
    /// whoever uses the field asks for null and leaves only its own feature out.
    /// </summary>
    internal static class Lookup
    {
        public static T Find<T>(string feature, Func<T> lookup) where T : class
        {
            try
            {
                return lookup();
            }
            catch (Exception e)
            {
                ModLog.Error(feature + ": off, TOR or the game has changed: " + e.Message);
                return null;
            }
        }
    }
}

namespace System.Runtime.CompilerServices
{
    /// <summary>Known to the compiler, but not part of .NET Framework 4.8: SubModule.Try gets the text of its step through it.</summary>
    [AttributeUsage(AttributeTargets.Parameter)]
    internal sealed class CallerArgumentExpressionAttribute : Attribute
    {
        public CallerArgumentExpressionAttribute(string parameterName) => ParameterName = parameterName;

        public string ParameterName { get; }
    }
}
