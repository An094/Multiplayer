using System;

/// <summary>
/// Command-line switches of a player build:
/// <c>-gmScene 05_Reconciliation -gmRole client -gmDemo -gmShots &lt;dir&gt; -gmPort 7811</c>.
/// </summary>
public static class GameCli
{
    public static bool Has(string flag)
    {
        foreach (var a in Environment.GetCommandLineArgs())
            if (string.Equals(a, flag, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public static string Value(string flag)
    {
        var args = Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        return null;
    }
}
