using AppShelf.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AppShelf.ViewModels;

/// <summary>One package manager on the Settings page.</summary>
public partial class SourceItem : ObservableObject
{
    readonly Services _s;
    readonly IPackageProvider _provider;
    readonly string _website;

    [ObservableProperty] public partial bool IsFound { get; set; }
    [ObservableProperty] public partial bool IsMissing { get; set; }
    public string Name => _provider.DisplayName;
    public string GetName => $"Get {Name}";
    public string Description { get; }

    public SourceItem(Services s, IPackageProvider provider)
    {
        _s = s;
        _provider = provider;
        (Description, _website) = provider.Id switch
        {
            "scoop" => ("Portable apps and command-line tools. Searches the buckets you have added.", "https://scoop.sh"),
            "choco" => ("Desktop apps and tools. Windows asks for permission each time.", "https://chocolatey.org/install"),
            "npm" => ("Command-line tools installed globally with npm.", "https://nodejs.org"),
            "bun" => ("Command-line tools installed globally with Bun.", "https://bun.sh"),
            "pip" => ("Python packages in your main Python installation. Search needs the exact name.", "https://www.python.org/downloads/"),
            "uv" => ("Python tools, each kept separate. Search needs the exact name.", "https://docs.astral.sh/uv/"),
            "cargo" => ("Rust programs, built on your PC. Installs can take several minutes.", "https://rustup.rs"),
            "dotnet" => ("Global .NET tools. Needs the .NET SDK, not just the runtime.", "https://dotnet.microsoft.com/download"),
            "pwsh" => ("Modules for PowerShell 7, from the PowerShell Gallery.", "https://aka.ms/powershell"),
            "powershell" => ("Modules for the PowerShell that comes with Windows, from the PowerShell Gallery.", "https://learn.microsoft.com/powershell/"),
            "vcpkg" => ("C++ libraries, built on your PC. Installs can take a long time.", "https://vcpkg.io"),
            _ => ("", "")
        };
        _ = LookAsync();
    }

    async Task LookAsync()
    {
        IsFound = await _provider.IsAvailableAsync();
        IsMissing = !IsFound;
    }

    public bool IsOn
    {
        get => _s.IsEnabled(_provider);
        set
        {
            if (value == IsOn) return;
            if (value) _s.Settings.Disabled.Remove(_provider.Id); else _s.Settings.Disabled.Add(_provider.Id);
            _s.Save();
            _ = _s.Library.ReloadAsync(_provider);
        }
    }

    [RelayCommand] void Get() => Ui.OpenLink(_website);
}
