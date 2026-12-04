using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using StarterNG.Domain.Settings;

namespace StarterNG.Infrastructure;

/// <summary>An adapter as DXGI describes it (DXGI_ADAPTER_DESC1).</summary>
/// <param name="DedicatedVideoMemory">The card's own memory; for a card in a processor, the share the firmware sets aside.</param>
public sealed record DxgiAdapter(string Description, uint VendorId, ulong DedicatedVideoMemory, uint Flags);

/// <summary>
/// The graphics cards of a Windows machine as DXGI lists them: the adapters Windows
/// draws with, whose drivers the simulator's OpenGL runs on too. The registry's list of
/// video devices is what each driver chose to write there, and some leave their card out of it.
/// </summary>
public static unsafe class DxgiAdapters
{
    private const uint MicrosoftVendor = 0x1414;
    private const uint SoftwareFlag = 2; // DXGI_ADAPTER_FLAG_SOFTWARE
    private const int NotFound = unchecked((int)0x887A0002); // DXGI_ERROR_NOT_FOUND
    private const int MostAdapters = 64;

    private static readonly Guid FactoryInterface = new("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1

    /// <summary>The cards among the adapters: not the Microsoft Basic Render Driver or any other software one.</summary>
    public static IReadOnlyList<GraphicsCard> Cards(IEnumerable<DxgiAdapter> adapters) =>
        adapters
            .Where(adapter => (adapter.Flags & SoftwareFlag) == 0 && adapter.VendorId != MicrosoftVendor)
            .Select(adapter => new GraphicsCard(adapter.Description.Trim(), (long)adapter.DedicatedVideoMemory))
            .Where(card => card.Name.Length > 0)
            // Two of the same card tell no more than one, as in the registry's list.
            .DistinctBy(card => card.Name)
            .ToList();

    /// <summary>Every adapter DXGI lists, software ones too; null when DXGI could not be asked.</summary>
    [SupportedOSPlatform("windows")]
    public static IReadOnlyList<DxgiAdapter>? Read()
    {
        IntPtr factory;
        try
        {
            Guid iid = FactoryInterface;
            if (CreateDXGIFactory1(&iid, &factory) < 0 || factory == IntPtr.Zero)
                return null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }

        try
        {
            // IDXGIFactory1::EnumAdapters1, after IUnknown's 3, IDXGIObject's 4 and IDXGIFactory's 5.
            var enumAdapters1 = (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Method(factory, 12);
            var adapters = new List<DxgiAdapter>();
            for (uint i = 0; i < MostAdapters; i++)
            {
                IntPtr adapter;
                int result = enumAdapters1(factory, i, &adapter);
                if (result == NotFound)
                    break;
                if (result < 0 || adapter == IntPtr.Zero)
                    return null;

                try
                {
                    // IDXGIAdapter1::GetDesc1, after IUnknown's 3, IDXGIObject's 4 and IDXGIAdapter's 3.
                    var getDesc1 = (delegate* unmanaged[Stdcall]<IntPtr, AdapterDesc1*, int>)Method(adapter, 10);
                    AdapterDesc1 desc;
                    if (getDesc1(adapter, &desc) >= 0)
                        adapters.Add(new DxgiAdapter(new string(desc.Description), desc.VendorId,
                                                     desc.DedicatedVideoMemory, desc.Flags));
                }
                finally
                {
                    Release(adapter);
                }
            }

            return adapters;
        }
        finally
        {
            Release(factory);
        }
    }

    private static void* Method(IntPtr instance, int slot) => (*(void***)instance)[slot];

    private static void Release(IntPtr instance) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Method(instance, 2))(instance);

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(Guid* riid, IntPtr* factory);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct AdapterDesc1
    {
        public fixed char Description[128];
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public uint AdapterLuidLow;
        public int AdapterLuidHigh;
        public uint Flags;
    }
}
