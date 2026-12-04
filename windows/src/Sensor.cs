// One reading: CPU temperature (through PawnIO), clock, load and, on Intel, package power.
using System;
using System.Diagnostics;
using System.Threading;
using Microsoft.Win32;

namespace Tempwatch
{
    public struct Reading
    {
        public double C, Mhz, LoadPct;
        public double? Watts;
    }

    public sealed class Sensor : IDisposable
    {
        const uint MsrRaplPowerUnit = 0x606, MsrPkgEnergyStatus = 0x611;
        const uint MsrTemperatureTarget = 0x1A2, MsrPackageThermStatus = 0x1B1;
        const uint SmnThmTconCurTmp = 0x00059800;

        public readonly string Vendor;           // "Intel" or "AMD"
        public readonly string Model;            // the CPU's name, as Windows reports it
        public readonly int? TjMax;              // where the chip throttles: Intel's register, AMD's table
        readonly PawnIO io;
        readonly Mutex pciLock;                  // other tools that touch PCI config space share this name
        readonly double joulesPerUnit;
        uint lastEnergy; DateTime lastEnergyAt;
        readonly PerformanceCounter perf, util;
        readonly double baseMhz;

        public Sensor()
        {
            const string cpuKey = @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0";
            string vendorId = (string)Registry.GetValue(cpuKey, "VendorIdentifier", "") ?? "";
            Model = ((string)Registry.GetValue(cpuKey, "ProcessorNameString", "") ?? "").Trim();
            if (vendorId == "GenuineIntel")
            {
                Vendor = "Intel";
                io = PawnIO.Open("IntelMSR.bin");
                TjMax = Decode.IntelTjMax(io.ReadMsr(MsrTemperatureTarget));
                try
                {
                    joulesPerUnit = Decode.RaplJoulesPerUnit(io.ReadMsr(MsrRaplPowerUnit));
                    lastEnergy = (uint)io.ReadMsr(MsrPkgEnergyStatus); lastEnergyAt = DateTime.UtcNow;
                }
                catch (Exception) { joulesPerUnit = 0; }     // no RAPL: no watts, the rest still works
            }
            else if (vendorId == "AuthenticAMD")
            {
                Vendor = "AMD";
                io = PawnIO.Open("AMDFamily17.bin");
                pciLock = OpenPciLock();
                using (var s = typeof(Sensor).Assembly.GetManifestResourceStream("Tempwatch.amd-tjmax.txt"))
                using (var r = new System.IO.StreamReader(s))
                    TjMax = Decode.AmdTjMax(r.ReadToEnd(), Model);
            }
            else throw new PlatformNotSupportedException("unknown CPU vendor: " + vendorId);

            baseMhz = Convert.ToDouble(Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0", "~MHz", 0));
            try
            {
                perf = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total");
                util = new PerformanceCounter("Processor Information", "% Processor Utility", "_Total");
                perf.NextValue(); util.NextValue();      // the first read of a rate counter is always 0
            }
            catch (Exception) { perf = util = null; }
        }

        // Hardware tools share this lock around PCI configuration access. Whoever creates it first
        // sets who may use it: created by a SYSTEM process with the default permissions, it locks out
        // an administrator's `tempwatch now` and other tools. So create it open to everyone. If
        // another tool made it unreachable, read without it.
        static Mutex OpenPciLock()
        {
            const string name = @"Global\Access_PCI";
            try
            {
                var sec = new System.Security.AccessControl.MutexSecurity();
                sec.AddAccessRule(new System.Security.AccessControl.MutexAccessRule(
                    new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.WorldSid, null),
                    System.Security.AccessControl.MutexRights.Synchronize | System.Security.AccessControl.MutexRights.Modify,
                    System.Security.AccessControl.AccessControlType.Allow));
                return new Mutex(false, name, out _, sec);
            }
            catch (UnauthorizedAccessException)
            {
                try
                {
                    return Mutex.OpenExisting(name, System.Security.AccessControl.MutexRights.Synchronize |
                                                    System.Security.AccessControl.MutexRights.Modify);
                }
                catch (Exception) { return null; }
            }
        }

        public double ReadC()
        {
            if (Vendor == "Intel") return Decode.IntelPackageC(io.ReadMsr(MsrPackageThermStatus), TjMax.Value);
            bool held = false;
            try
            {
                if (pciLock != null)
                    try { held = pciLock.WaitOne(500); } catch (AbandonedMutexException) { held = true; }
                return Decode.AmdC(io.ReadSmn(SmnThmTconCurTmp));
            }
            finally { if (held) pciLock.ReleaseMutex(); }
        }

        public Reading Read()
        {
            var r = new Reading { C = ReadC() };
            if (perf != null)
            {
                r.Mhz = baseMhz * perf.NextValue() / 100.0;
                r.LoadPct = Math.Min(100, util.NextValue());
            }
            if (joulesPerUnit > 0)
            {
                uint e = (uint)io.ReadMsr(MsrPkgEnergyStatus); var now = DateTime.UtcNow;
                r.Watts = Decode.Watts(lastEnergy, e, joulesPerUnit, (now - lastEnergyAt).TotalSeconds);
                lastEnergy = e; lastEnergyAt = now;
            }
            return r;
        }

        public void Dispose()
        {
            io?.Dispose(); pciLock?.Dispose(); perf?.Dispose(); util?.Dispose();
        }
    }
}
