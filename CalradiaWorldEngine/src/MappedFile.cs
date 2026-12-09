using System;
using System.IO;
using System.IO.MemoryMappedFiles;

namespace CalradiaWorldEngine
{
    /// <summary>
    /// A whole file mapped read-only into the process, for big tables native code reads through a pointer (the terrain flora masks: 2.6 GB
    /// on the whole map). Unlike a private copy, a read-only file mapping takes no commit charge, only the pages that are read become
    /// resident, and Windows can drop them again under memory pressure and read them back from the file. The file stays open (shared for
    /// reading) until Dispose. Writing through the pointer is an access violation. Pure: tested offline (MappedFileTests).
    /// </summary>
    public sealed unsafe class MappedFile : IDisposable
    {
        private FileStream _stream;
        private MemoryMappedFile _map;
        private MemoryMappedViewAccessor _view;
        private byte* _base;

        public IntPtr Base => (IntPtr)_base;
        public long Size { get; }

        public MappedFile(string path)
        {
            try
            {
                _stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                Size = _stream.Length;
                if (Size == 0) throw new IOException(path + " is empty");
                _map = MemoryMappedFile.CreateFromFile(_stream, null, 0, MemoryMappedFileAccess.Read, null, HandleInheritability.None, true);
                _view = _map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
                _view.SafeMemoryMappedViewHandle.AcquirePointer(ref _base);
                _base += _view.PointerOffset;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (_base != null) { _view.SafeMemoryMappedViewHandle.ReleasePointer(); _base = null; }
            _view?.Dispose(); _view = null;
            _map?.Dispose(); _map = null;
            _stream?.Dispose(); _stream = null;
        }
    }
}
