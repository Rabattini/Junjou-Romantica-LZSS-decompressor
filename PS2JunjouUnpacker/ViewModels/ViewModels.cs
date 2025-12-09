using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;
using PS2JunjouUnpacker.Core;

namespace PS2JunjouUnpacker.ViewModels
{
    public class SignatureOption : INotifyPropertyChanged
    {
        public byte[] Signature { get; }
        public string Extension { get; }

        private bool _isEnabled;

        public SignatureOption(byte[] signature, string extension, bool isEnabled)
        {
            Signature = signature;
            Extension = extension;
            _isEnabled = isEnabled;
        }

        public string Name => Encoding.ASCII.GetString(Signature);

        public string DisplayText => $"{Name}  →  {Extension}";

        public bool IsEnabled
        {
            get => _isEnabled;
            set
            {
                if (_isEnabled == value) return;
                _isEnabled = value;
                OnPropertyChanged();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string? name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public class HitView
    {
        public int Offset { get; }
        public string OffsetHex => $"0x{Offset:X}";
        public string SignatureText { get; }

        public HitView(Hit h)
        {
            Offset = h.Offset;
            SignatureText = h.SigText;
        }
    }

    public class YklzEntryView
    {
        private readonly YklzEntry _e;

        public YklzEntryView(YklzEntry e) { _e = e; }

        public int Index => _e.Index;
        public int Offset => _e.Offset;
        public int? NextOffset => _e.NextOffset;

        public string OffsetHex => $"0x{_e.Offset:X}";
        public string NextOffsetHex => _e.NextOffset is null ? "-" : $"0x{_e.NextOffset.Value:X}";
        public string ChunkLenText => _e.ChunkLen is null ? "-" : _e.ChunkLen.Value.ToString();

        public int Method => _e.Method;
        public int ParamByte => _e.ParamByte;
        public string ParamHex => $"0x{_e.ParamByte:X2}";
        public int Shift => _e.Shift;
        public uint OutSize => _e.OutSize;
    }
}
