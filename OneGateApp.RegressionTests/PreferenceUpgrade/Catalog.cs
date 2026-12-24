namespace NeoOrder.OneGate.Data
{
    public class DApp
    {
        public int Id { get; init; }
        public bool IsGamingApp { get; init; }
    }
}

namespace NeoOrder.OneGate.Models
{
    public class CachedCollection<T> : List<T>
    {
        public bool Offline { get; set; }
        public int Loads { get; private set; }

        public Task LoadAsync(string url, TimeSpan duration)
        {
            Loads++;
            return Offline ? Task.FromException(new HttpRequestException()) : Task.CompletedTask;
        }
    }
}
