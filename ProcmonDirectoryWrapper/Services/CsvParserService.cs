using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.VisualBasic.FileIO;
using ProcmonDirectoryWrapper.Models;

namespace ProcmonDirectoryWrapper.Services
{
    /// <summary>
    /// Parses Procmon CSV output and applies data cleansing / filtering rules.
    /// Uses TextFieldParser to correctly handle fields containing commas.
    /// </summary>
    public class CsvParserService
    {
        /// <summary>
        /// Process name blacklist (case-insensitive). These are excluded as system noise.
        /// </summary>
        private static readonly HashSet<string> ProcessBlacklist = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer.exe",
            "MsMpEng.exe",
            "SearchIndexer.exe",
            "SearchProtocolHost.exe",
            "SearchFilterHost.exe",
            "svchost.exe",
            "sihost.exe",
            "csrss.exe"
        };

        /// <summary>
        /// Parses the Procmon CSV file and returns only entries matching all filter criteria.
        /// </summary>
        /// <param name="csvPath">Path to the Procmon-generated CSV file.</param>
        /// <param name="targetDirectory">The target directory prefix for path filtering.</param>
        /// <returns>List of filtered ProcmonEntry objects.</returns>
        public List<ProcmonEntry> ParseAndFilter(string csvPath, string targetDirectory)
        {
            if (!File.Exists(csvPath))
                throw new FileNotFoundException("CSV 文件不存在。", csvPath);

            // Normalize target directory: ensure it ends without trailing slash
            string normalizedTarget = targetDirectory.TrimEnd('\\', '/');

            var results = new List<ProcmonEntry>();

            using (var parser = new TextFieldParser(csvPath))
            {
                parser.TextFieldType = FieldType.Delimited;
                parser.SetDelimiters(",");
                parser.HasFieldsEnclosedInQuotes = true;
                parser.TrimWhiteSpace = false;

                // Read and map header row
                if (parser.EndOfData)
                    return results;

                string[] headers = parser.ReadFields();
                if (headers == null)
                    return results;

                // Build column index map (Procmon CSV headers may vary slightly)
                int colTime = FindColumnIndex(headers, "Time of Day");
                int colProcessName = FindColumnIndex(headers, "Process Name");
                int colPID = FindColumnIndex(headers, "PID");
                int colOperation = FindColumnIndex(headers, "Operation");
                int colPath = FindColumnIndex(headers, "Path");
                int colResult = FindColumnIndex(headers, "Result");

                // Validate required columns exist
                if (colPath < 0 || colOperation < 0 || colProcessName < 0)
                {
                    throw new FormatException(
                        "CSV 文件缺少必要的列（Path、Operation 或 Process Name）。请确认文件是由 Procmon 生成的。");
                }

                // Parse data rows
                while (!parser.EndOfData)
                {
                    string[] fields;
                    try
                    {
                        fields = parser.ReadFields();
                    }
                    catch (MalformedLineException)
                    {
                        // Skip malformed lines
                        continue;
                    }

                    if (fields == null)
                        continue;

                    // Extract values safely
                    string path = SafeGetField(fields, colPath);
                    string operation = SafeGetField(fields, colOperation);
                    string processName = SafeGetField(fields, colProcessName);

                    // Apply filter rules (all must pass)
                    if (!PassesAllFilters(path, operation, processName, normalizedTarget))
                        continue;

                    var entry = new ProcmonEntry();
                    entry.Time = SafeGetField(fields, colTime);
                    entry.ProcessName = processName;
                    entry.PID = SafeGetField(fields, colPID);
                    entry.Operation = operation;
                    entry.Path = path;
                    entry.Result = SafeGetField(fields, colResult);
                    results.Add(entry);
                }
            }

            return results;
        }

        /// <summary>
        /// Checks whether a row passes all three filter criteria.
        /// </summary>
        private bool PassesAllFilters(string path, string operation, string processName, string normalizedTarget)
        {
            // Rule 1: Path must start with target directory (case-insensitive)
            if (string.IsNullOrEmpty(path))
                return false;

            // Match exact directory prefix: path must start with "targetDir\" or equal targetDir
            bool pathMatch = path.StartsWith(normalizedTarget + "\\", StringComparison.OrdinalIgnoreCase) ||
                             path.Equals(normalizedTarget, StringComparison.OrdinalIgnoreCase);
            if (!pathMatch)
                return false;

            // Rule 2: Operation must contain "Read" OR equal "CreateFile" (case-insensitive)
            if (string.IsNullOrEmpty(operation))
                return false;

            bool operationMatch =
                operation.IndexOf("Read", StringComparison.OrdinalIgnoreCase) >= 0 ||
                operation.Equals("CreateFile", StringComparison.OrdinalIgnoreCase);

            if (!operationMatch)
                return false;

            // Rule 3: Process name must NOT be in blacklist
            if (string.IsNullOrEmpty(processName))
                return false;

            if (ProcessBlacklist.Contains(processName))
                return false;

            return true;
        }

        /// <summary>
        /// Finds column index by header name (case-insensitive).
        /// Returns -1 if not found.
        /// </summary>
        private static int FindColumnIndex(string[] headers, string columnName)
        {
            for (int i = 0; i < headers.Length; i++)
            {
                if (headers[i].Trim().Equals(columnName, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }

        /// <summary>
        /// Safely retrieves a field value by index, returning empty string if out of range.
        /// </summary>
        private static string SafeGetField(string[] fields, int index)
        {
            if (index < 0 || index >= fields.Length)
                return string.Empty;
            return fields[index] ?? string.Empty;
        }

        /// <summary>
        /// Exports a list of ProcmonEntry objects to a CSV file.
        /// </summary>
        public static void ExportToCsv(IEnumerable<ProcmonEntry> entries, string outputPath)
        {
            using (var writer = new StreamWriter(outputPath, false, Encoding.UTF8))
            {
                // Write header
                writer.WriteLine("\"Time\",\"Process Name\",\"PID\",\"Operation\",\"Path\",\"Result\"");

                // Write data rows
                foreach (var entry in entries)
                {
                    writer.WriteLine(string.Format("\"{0}\",\"{1}\",\"{2}\",\"{3}\",\"{4}\",\"{5}\"",
                        EscapeCsvField(entry.Time),
                        EscapeCsvField(entry.ProcessName),
                        EscapeCsvField(entry.PID),
                        EscapeCsvField(entry.Operation),
                        EscapeCsvField(entry.Path),
                        EscapeCsvField(entry.Result)));
                }
            }
        }

        /// <summary>
        /// Escapes a CSV field value (doubles internal quotes).
        /// </summary>
        private static string EscapeCsvField(string value)
        {
            if (string.IsNullOrEmpty(value))
                return string.Empty;
            return value.Replace("\"", "\"\"");
        }
    }
}
