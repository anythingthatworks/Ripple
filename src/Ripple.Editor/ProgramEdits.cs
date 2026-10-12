using Ripple.Language;
using Ripple.Runtime;

namespace Ripple.Editor;

/// <summary>
/// Carries out the file operations of a rename or a code action (C9, C10): each fragment is written to a temporary
/// dotfile and moved into place, so a crash cannot leave a half-written program on disk; the file watcher ignores
/// dotfiles. Everything happens under the host's reload lock and ends with exactly one reload, which moves running state
/// to renamed variables.
/// </summary>
public static class ProgramEdits
{
    public static ReloadResult Apply(ProgramHost host, IReadOnlyList<FileOp> ops, IReadOnlyDictionary<string, string>? renames = null) =>
        host.Reload(() =>
        {
            foreach (var op in ops)
            {
                var path = Path.Combine(host.Directory, op.Fragment + ".cs");
                switch (op.Op)
                {
                    case FileOp.Write:
                        WriteAtomically(path, op.Text ?? "");
                        break;
                    case FileOp.Delete:
                        if (File.Exists(path)) File.Delete(path);
                        break;
                    case FileOp.Rename:
                        var target = Path.Combine(host.Directory, op.To + ".cs");
                        if (op.Text is not null) WriteAtomically(target, op.Text);
                        else File.Move(path, target, overwrite: false);
                        if (op.Text is not null && File.Exists(path)) File.Delete(path);
                        break;
                    default:
                        throw new InvalidOperationException($"Unknown file operation '{op.Op}'.");
                }
            }
        }, renames);

    /// <summary>The file operations of a rename: every changed fragment's new text, written under its new name if it moves.</summary>
    public static IReadOnlyList<FileOp> FromRename(RenameResult rename)
    {
        var ops = new List<FileOp>();
        var moves = rename.FileRenames.ToDictionary(r => r.From, r => r.To, StringComparer.Ordinal);
        foreach (var (fragment, text) in rename.NewTexts)
            ops.Add(moves.TryGetValue(fragment, out var to) ? new FileOp(FileOp.Rename, fragment, text, to) : new FileOp(FileOp.Write, fragment, text));
        foreach (var (from, to) in moves.Where(m => !rename.NewTexts.ContainsKey(m.Key)))
            ops.Add(new FileOp(FileOp.Rename, from, null, to));
        return ops;
    }

    private static void WriteAtomically(string path, string text)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, "." + Path.GetFileName(path) + ".tmp");
        File.WriteAllText(temporary, text);
        File.Move(temporary, path, overwrite: true);
    }
}
