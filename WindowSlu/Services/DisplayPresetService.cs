using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using WindowSlu.Models;

namespace WindowSlu.Services
{
    /// <summary>Saved display presets (display-presets.json), with the same save and Undo rules as window presets.</summary>
    public sealed class DisplayPresetService : INotifyPropertyChanged
    {
        private readonly string _filePath;
        private readonly Stack<(DisplayPreset Item, int Index)> _deleted = new();

        public DisplayPresetService(string? filePath = null)
        {
            _filePath = filePath ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WindowSlu", "display-presets.json");
            Load();
        }

        public ObservableCollection<DisplayPreset> Presets { get; } = new();
        public string? LastError { get; private set; }

        public void Load()
        {
            var data = JsonFileStore.Load<DisplayPresetData>(_filePath, out var error);
            LastError = error;
            if (data == null) return;
            Presets.Clear();
            foreach (var preset in data.Presets ?? new()) { preset.Entries ??= new(); Presets.Add(preset); }
        }

        public bool Save()
        {
            bool saved = JsonFileStore.Save(_filePath, new DisplayPresetData { Presets = Presets.ToList() }, out var error);
            LastError = error;
            return saved;
        }

        /// <summary>Adds a preset and saves; on a failed save the preset is not added.</summary>
        public bool Add(DisplayPreset preset)
        {
            Presets.Add(preset);
            if (Save()) return true;
            Presets.Remove(preset);
            return false;
        }

        public DisplayPreset? GetById(string id) => Presets.FirstOrDefault(p => p.Id == id);

        /// <summary>A name not used yet: "Remote", "Remote 2", ...</summary>
        public string UniqueName(string baseName)
        {
            if (!Presets.Any(p => string.Equals(p.Name, baseName, StringComparison.OrdinalIgnoreCase))) return baseName;
            for (int i = 2; ; i++)
            {
                string name = $"{baseName} {i}";
                if (!Presets.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase))) return name;
            }
        }

        public bool CanUndoDeletion => _deleted.Count > 0;
        public string UndoDescription => CanUndoDeletion ? $"Undo delete '{_deleted.Peek().Item.Name}'" : "Nothing to undo";

        public bool Delete(string id)
        {
            var item = GetById(id);
            if (item == null) return false;
            int index = Presets.IndexOf(item);
            Presets.RemoveAt(index);
            if (!Save()) { Presets.Insert(index, item); return false; }
            _deleted.Push((item, index)); NotifyUndo(); return true;
        }

        public bool IsDeleted(DisplayPreset item) => _deleted.Any(e => ReferenceEquals(e.Item, item));

        /// <summary>Restores <paramref name="target"/> (a history entry's own item) or, when null, the latest deletion.</summary>
        public bool UndoDelete(DisplayPreset? target, out DisplayPreset? restored)
        {
            restored = null;
            var entries = _deleted.ToList(); // newest first
            int position = target == null ? (entries.Count > 0 ? 0 : -1) : entries.FindIndex(e => ReferenceEquals(e.Item, target));
            if (position < 0) return false;
            var entry = entries[position];
            Presets.Insert(Math.Min(entry.Index, Presets.Count), entry.Item);
            if (!Save()) { Presets.Remove(entry.Item); return false; }
            entries.RemoveAt(position);
            _deleted.Clear();
            for (int i = entries.Count - 1; i >= 0; i--) _deleted.Push(entries[i]);
            restored = entry.Item; NotifyUndo(); return true;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void NotifyUndo()
        {
            PropertyChanged?.Invoke(this, new(nameof(CanUndoDeletion)));
            PropertyChanged?.Invoke(this, new(nameof(UndoDescription)));
        }
    }
}
