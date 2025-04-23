using UnityEditor;
using System;
[InitializeOnLoad]
public class ForceRbenvRuby
{
    static ForceRbenvRuby()
    {
        // Paths to the rbenv and Ruby directories
        const string rbenvShims = "/Users/Patron/.rbenv/shims"; // rbenv shims path
        const string rbenvRoot = "/Users/Patron/.rbenv"; // rbenv root path
        const string rubyBin = "/Users/Patron/.rbenv/versions/3.2.2/bin"; // Ruby bin path
        // Get the current PATH
        var oldPath = Environment.GetEnvironmentVariable("PATH") ?? "";
        // Prepend rbenv paths to ensure Unity can find them
        if (!oldPath.StartsWith(rbenvShims + ":"))
            oldPath = rbenvShims + ":" + oldPath;
        if (!oldPath.StartsWith(rubyBin + ":"))
            oldPath = rubyBin + ":" + oldPath;
        // Ensure rbenv is initialized by setting RBENV_ROOT and adjusting the PATH for Unity
        Environment.SetEnvironmentVariable("RBENV_ROOT", rbenvRoot, EnvironmentVariableTarget.Process);
        // Set the new PATH for Unity's process
        Environment.SetEnvironmentVariable("PATH", oldPath, EnvironmentVariableTarget.Process);
    }
}