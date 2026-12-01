using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;

namespace ZsyncUnity.Tests
{
    public class ZsyncMainThreadTests
    {
        [Test]
        public void InitializeCreatesExactlyOnePumpHost()
        {
            ZsyncMainThread.Initialize();
            ZsyncMainThread.Initialize();

            var hosts = Resources.FindObjectsOfTypeAll<ZsyncPumpHost>();
            Assert.AreEqual(1, hosts.Length);
            Assert.AreEqual("ZsyncUnity.MainThread", hosts[0].gameObject.name);
        }

        [Test]
        public void RunFromWorkerThreadDoesNotThrow()
        {
            ZsyncMainThread.Initialize();
            Task.Run(() => ZsyncMainThread.Run(() => { })).GetAwaiter().GetResult();
        }
    }
}
