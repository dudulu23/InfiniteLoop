namespace AscNet.Logging
{
    public class ThreadSafeStreamWriter : IDisposable
    {
        private static ThreadSafeStreamWriter? _instance;

        private readonly StreamWriter _writer;

        private bool disposedValue;

        // TODO: add support for configuring
        private string _logFilePath = "log.log";

        private object _lock = new object();

        private ThreadSafeStreamWriter()
        {
            // ASCNET_FILE_LOG=1 diagnostics are read while the server is still running, so lines have to reach
            // the file immediately instead of sitting in the writer's buffer until Dispose.
            _writer = new StreamWriter(_logFilePath, true) { AutoFlush = true };
        }

        public static ThreadSafeStreamWriter Instance
        {
            get
            {
                return _instance ??= new ThreadSafeStreamWriter();
            }
        }

        public void AppendLine(string line)
        {
            lock (_lock)
            {
                _writer.WriteLine(line);
            }
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    _writer.Flush();
                    _writer.Close();
                    _writer.Dispose();
                }
                disposedValue = true;
            }
        }

        public void Dispose()
        {
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }
    }
}
