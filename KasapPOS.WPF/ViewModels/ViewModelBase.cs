using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using KasapPOS.WPF.Helpers;
using KasapPOS.WPF.Services;

namespace KasapPOS.WPF.ViewModels;

public abstract class ViewModelBase : INotifyPropertyChanged
{
    private FormDraftSession? _formDraft;
    private string _draftStatus = string.Empty;
    public string DraftStatus => _draftStatus;
    public bool CanUseDraft => _formDraft?.Ready ?? true;
    public ICommand RetryDraftCommand => new RelayCommand(_ => _formDraft?.Retry(), _ => _formDraft?.CanManage == true);
    public ICommand DiscardDraftCommand => new RelayCommand(_ => _formDraft?.Discard(), _ => _formDraft?.CanManage == true);
    internal void AttachDraft(FormDraftSession draft) { _formDraft = draft; SetDraftStatus("Taslak kontrol ediliyor…"); }
    internal void SetDraftStatus(string text)
    {
        _draftStatus = text;
        OnPropertyChanged(nameof(DraftStatus)); OnPropertyChanged(nameof(CanUseDraft));
        OnPropertyChanged("CanEdit"); OnPropertyChanged("CanEditSale");
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }
}
