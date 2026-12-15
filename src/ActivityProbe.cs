using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UsageWidget
{
    /// <summary>
    /// 대화 기록 파일이 늘어났는지 보고 사용 중인지 판단한다. 내용은 읽지 않고 크기만 본다.
    /// 코덱스는 파일을 연 채로 계속 쓰는데, 이때 윈도우는 변경 알림을 보내지 않고 폴더 목록의 크기도
    /// 갱신하지 않는다. 그래서 최근 파일을 직접 열어 실제 크기를 확인한다.
    /// </summary>
    class ActivityProbe
    {
        const int Watched = 10;
        static readonly TimeSpan ScanInterval = TimeSpan.FromMinutes(1);

        readonly string dir;
        Dictionary<string, long> sizes;
        DateTime scannedUtc;

        public ActivityProbe(string dir) { this.dir = dir; }

        /// <summary>지난번 호출 뒤로 기록이 늘었으면 true. 첫 호출은 기준만 잡는다.</summary>
        public bool Changed()
        {
            try
            {
                bool changed = false;
                if (sizes == null || DateTime.UtcNow - scannedUtc >= ScanInterval) changed = Scan();
                foreach (string file in sizes.Keys.ToList())
                {
                    long size = Size(file);
                    if (size != sizes[file]) changed = true;
                    sizes[file] = size;
                }
                return changed;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        bool Scan()
        {
            scannedUtc = DateTime.UtcNow;
            Dictionary<string, long> before = sizes;
            sizes = new Dictionary<string, long>();
            if (!Directory.Exists(dir)) return false;

            DateTime newest = DateTime.UtcNow - ScanInterval - ScanInterval;
            bool appeared = false;
            foreach (FileInfo file in new DirectoryInfo(dir).EnumerateFiles("*.jsonl", SearchOption.AllDirectories)
                .OrderByDescending(f => f.LastWriteTimeUtc).Take(Watched))
            {
                long known;
                bool tracked = before != null && before.TryGetValue(file.FullName, out known);
                sizes[file.FullName] = tracked ? before[file.FullName] : Size(file.FullName);
                if (before != null && !tracked && file.LastWriteTimeUtc >= newest) appeared = true;
            }
            return appeared;
        }

        static long Size(string file)
        {
            try
            {
                using (FileStream s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    return s.Length;
            }
            catch (IOException) { return -1; }
            catch (UnauthorizedAccessException) { return -1; }
        }
    }
}
