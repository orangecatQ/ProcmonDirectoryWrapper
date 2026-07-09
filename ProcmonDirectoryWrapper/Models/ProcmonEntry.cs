namespace ProcmonDirectoryWrapper.Models
{
    /// <summary>
    /// Represents a single filtered entry from Procmon CSV output.
    /// </summary>
    public class ProcmonEntry
    {
        public string Time { get; set; }
        public string ProcessName { get; set; }
        public string PID { get; set; }
        public string Operation { get; set; }
        public string Path { get; set; }
        public string Result { get; set; }
    }
}
