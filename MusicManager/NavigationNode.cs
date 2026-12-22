using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace MusicManager
{
    /// <summary>An entry in the library tree. A node without a filter shows every track.</summary>
    public class NavigationNode : INotifyPropertyChanged
    {
        private bool isSelected;
        private bool isExpanded;

        public event PropertyChangedEventHandler? PropertyChanged;

        public NavigationNode(string name, Func<MusicTrack, bool>? filter = null)
        {
            Name = name;
            Filter = filter;
        }

        public string Name { get; }
        public Func<MusicTrack, bool>? Filter { get; }
        public ObservableCollection<NavigationNode> Children { get; } = new();

        public bool IsSelected
        {
            get => isSelected;
            set => SetField(ref isSelected, value);
        }

        public bool IsExpanded
        {
            get => isExpanded;
            set => SetField(ref isExpanded, value);
        }

        // Read by screen readers as the name of the tree item
        public override string ToString() => Name;

        private void SetField(ref bool field, bool value, [CallerMemberName] string? propertyName = null)
        {
            if (field == value) return;
            field = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
