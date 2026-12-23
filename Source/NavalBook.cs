using System;
using System.IO;
using System.Text;

namespace EnigmaMod
{
    // Campaign order from the original mod, repaginated as M.Dv. 98 §3-6.
    // Both lists use one permutation. This is not a transcription of Prüf-Nr. 992.
    internal static class NavalBook
    {
        private const string DataFile = "naval-register-columns.bin";
        private static readonly object LoadLock = new object();
        internal static string DataDirectory { get; set; }
        private static byte[] registerColumns;
        private static int[] columns;

        private static byte[] RegisterColumns
        {
            get
            {
                if (registerColumns != null) return registerColumns;
                lock (LoadLock)
                {
                    if (registerColumns == null)
                        registerColumns = LoadRegisterColumns();
                    return registerColumns;
                }
            }
        }

        private static int[] Columns
        {
            get
            {
                if (columns != null) return columns;
                lock (LoadLock)
                {
                    if (columns == null)
                        columns = Index();
                    return columns;
                }
            }
        }

        private static byte[] LoadRegisterColumns()
        {
            string rel = Path.Combine("Data", DataFile);
            if (!string.IsNullOrEmpty(DataDirectory))
            {
                string direct = Path.Combine(DataDirectory, rel);
                if (File.Exists(direct)) return File.ReadAllBytes(direct);
            }
            string[] bases = {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "Models"),
                Path.Combine(Environment.CurrentDirectory, "Models")
            };
            foreach (string root in bases)
            {
                string candidate = Path.Combine(root, rel);
                if (File.Exists(candidate)) return File.ReadAllBytes(candidate);
            }
            try
            {
                string dir = Path.GetDirectoryName(typeof(NavalBook).Assembly.Location);
                while (!string.IsNullOrEmpty(dir))
                {
                    string candidate = Path.Combine(dir, "Models", rel);
                    if (File.Exists(candidate)) return File.ReadAllBytes(candidate);
                    string parent = Path.GetDirectoryName(dir);
                    if (parent == dir) break;
                    dir = parent;
                }
            }
            catch
            {
                // Ignore assembly location errors on dynamic/in-memory assemblies.
            }
            throw new FileNotFoundException("Missing NavalBook data file: Models/Data/" + DataFile);
        }

        internal static int Rows(int column) => column == 733 ? 8 : 24;
        internal static string Group(int column, int row)
        {
            if (column < 1 || column > 733 || row < 0 || row >= Rows(column))
                throw new ArgumentOutOfRangeException();
            return Encoding.ASCII.GetString(RegisterColumns, ((column - 1) * 24 + row) * 3, 3);
        }

        private static int[] Index()
        {
            byte[] raw = RegisterColumns;
            var index = new int[26 * 26 * 26];
            for (int i = 0; i < index.Length; i++)
            {
                int offset = i * 3;
                int n = ((raw[offset] - 65) * 26 + raw[offset + 1] - 65) * 26 + raw[offset + 2] - 65;
                if (index[n] != 0) throw new InvalidOperationException("Duplicate Kenngruppe");
                index[n] = 1 + i / 24;
            }
            return index;
        }
        internal static int Column(int a, int b, int c) => Columns[(a * 26 + b) * 26 + c];

        internal sealed class Range
        {
            internal readonly Network Net;
            internal readonly int First, Last;
            internal Range(Network net, int first, int last) { Net = net; First = first; Last = last; }
            internal string Pick(Random random)
            {
                int col = random.Next(First, Last + 1);
                return Group(col, random.Next(Rows(col)));
            }
        }

        // Campaign allocation, not an archival Zuteilungsliste. Last range reserved for procedures.
        internal static readonly Range Procedure = new Range(Network.Legacy, 481, 733);
        internal static readonly Range[] Allocations ={
            new Range(Network.Hydra,1,80), new Range(Network.Front,81,160),
            new Range(Network.Triton,161,240), new Range(Network.Medusa,241,320),
            new Range(Network.Niobe,321,400), new Range(Network.Aegir,401,480), Procedure
        };
        internal static string Signal(Network net, Random random)
        {
            foreach (var range in Allocations)
                if (range.Net == net && range != Procedure) return range.Pick(random);
            throw new ArgumentOutOfRangeException(nameof(net));
        }
    }
}
