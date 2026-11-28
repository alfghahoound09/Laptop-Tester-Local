using System.ComponentModel;
using LaptopTester.Core.Localization;

namespace LaptopTester.App.Services;

/// <summary>Live WPF binding bridge to LocalizationService. Raises PropertyChanged("Item[]") whenever language changes.</summary>
public sealed class LocProxy : INotifyPropertyChanged
{
    public static LocProxy Instance { get; } = new();

    private LocalizationService _service = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public string CurrentLanguage => _service.CurrentLanguage;

    public string this[string key] => _service.Get(key);

    public string Format(string key, params object[] args) => _service.Format(key, args);

    public void Attach(LocalizationService service)
    {
        if (ReferenceEquals(_service, service))
        {
            NotifyAll();
            return;
        }

        _service.LanguageChanged -= OnLanguageChanged;
        _service = service;
        _service.LanguageChanged += OnLanguageChanged;
        NotifyAll();
    }

    private void OnLanguageChanged() => NotifyAll();

    private void NotifyAll()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
    }
}
