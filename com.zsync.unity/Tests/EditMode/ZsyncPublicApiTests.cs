using System.Collections;
using System.IO;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using ZsyncUnity;

namespace ZsyncUnity.Tests
{
    public class ZsyncPublicApiTests
    {
        [UnityTest]
        public IEnumerator MissingControlThroughRetriesFailsAsynchronously()
        {
            var directory = Path.Combine(Path.GetTempPath(), "zsync-public-" + System.Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var output = Path.Combine(directory, "out.bin");
                var options = new ZsyncOptions
                {
                    RetryCount = 2,
                    RetryDelayMilliseconds = 50,
                    TimeoutSeconds = 5
                };

                LogAssert.Expect(LogType.Error, new Regex("^\\[Zsync\\] .*", RegexOptions.Singleline));
                var task = Zsync.zsync("", "http://127.0.0.1:1/data.bin", output, options);
                var deadline = Time.realtimeSinceStartup + 20f;
                while (!task.IsCompleted && Time.realtimeSinceStartup < deadline)
                {
                    yield return null;
                }

                Assert.IsTrue(task.IsCompleted, "The task did not complete; the main-thread pump may be stalled.");
                Assert.IsNotNull(task.Exception);
                Assert.IsFalse(File.Exists(output));
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }
    }
}
