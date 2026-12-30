using System.Threading.Tasks;
using Avalonia.Controls;
using StarterNG.Application;
using StarterNG.Application.Abstractions;
using StarterNG.Infrastructure;

namespace StarterNG.Views;

/// <summary>Says that Windows blocked the simulator and where to turn that off, and offers Microsoft's page on it.</summary>
public static class AppControlNotice
{
    public static async Task ShowAsync(Window owner, IProcessLauncher processes, string executable, string? detail)
    {
        string blocked = string.IsNullOrEmpty(detail) ? executable : $"{executable}\n{detail}";
        if (await MessageBox.Show(owner, $"{blocked}\n\n{App.Loc["AppControlBlocked"]}", App.Loc["ExeLaunchFailed"],
                                  MessageBoxButtons.YesNo, App.Loc["AppControlGuide"], App.Loc["Cancel"]))
            processes.OpenInShell(AppControl.Guide);
    }

    /// <summary>The same for a simulator that ended as one of its libraries was blocked; false when it ended otherwise.</summary>
    public static async Task<bool> ShowForLibraryAsync(Window owner, IProcessLauncher processes, string executable,
                                                       SimulatorExit exit)
    {
        if (!AppControl.BlockedLibrary(exit.ExitCode))
            return false;

        Diagnostics.Log($"{executable}: a library blocked by application control, exit code {exit.DescribeCode()}");
        await ShowAsync(owner, processes, executable, string.Format(App.Loc["SimExitCode"], exit.DescribeCode()));
        return true;
    }
}
