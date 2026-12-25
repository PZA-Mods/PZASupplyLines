// Test stand-in for War Orchestration's shared limit: the same name and methods. Author: PZA. Licence: GPLv3 or later.
namespace War.Orchestration;

public sealed class RealSquadBudget(int cap = 4)
{
    public readonly HashSet<string> Claims = [];
    public bool Claim(string key) => Claims.Contains(key) || (Claims.Count < cap && Claims.Add(key));
    public void Release(string key) => Claims.Remove(key);
    public void ReleaseAll(string prefix) => Claims.RemoveWhere(k => k.StartsWith(prefix, StringComparison.Ordinal));
}
