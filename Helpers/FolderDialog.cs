using System.Runtime.InteropServices;

namespace Fold11Next.Helpers;

public static class FolderDialog
{
    private const uint FOS_PICKFOLDERS = 0x00000020;
    private const uint FOS_FORCEFILESYSTEM = 0x00000040;
    private const uint FOS_ALLOWMULTISELECT = 0x00000200;
    private const uint FOS_PATHMUSTEXIST = 0x00000800;
    private const uint SIGDN_FILESYSPATH = 0x80058000;

    public static List<string> PickFolders(IntPtr ownerHwnd, string? title = null)
    {
        IFileOpenDialog? dialog = null;
        try
        {
            var guid = new Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7");
            dialog = (IFileOpenDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(guid)!)!;

            dialog.GetOptions(out uint options);
            dialog.SetOptions(options | FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_ALLOWMULTISELECT | FOS_PATHMUSTEXIST);
            dialog.SetTitle(title ?? Services.I18nService.Text("PickFoldersDefault"));

            int hr = dialog.Show(ownerHwnd);
            if (hr != 0) return new List<string>();

            var paths = new List<string>();
            if (dialog.GetResults(out IShellItemArray? items) == 0 && items != null)
            {
                uint count = 0;
                items.GetCount(out count);
                for (uint i = 0; i < count; i++)
                {
                    IShellItem? item = null;
                    items.GetItemAt(i, out item);
                    if (item != null)
                    {
                        if (item.GetDisplayName(SIGDN_FILESYSPATH, out IntPtr namePtr) == 0 && namePtr != IntPtr.Zero)
                        {
                            var path = Marshal.PtrToStringUni(namePtr);
                            Marshal.FreeCoTaskMem(namePtr);
                            if (!string.IsNullOrWhiteSpace(path)) paths.Add(path);
                        }
                        Marshal.ReleaseComObject(item);
                    }
                }
                Marshal.ReleaseComObject(items);
            }
            return paths;
        }
        catch
        {
            return new List<string>();
        }
        finally
        {
            if (dialog != null) Marshal.ReleaseComObject(dialog);
        }
    }


    private const uint FOS_FILEMUSTEXIST = 0x00001000;
    private const uint FOS_OVERWRITEPROMPT = 0x00000002;

    public static List<string> PickFiles(IntPtr ownerHwnd, string title)
    {
        IFileOpenDialog? dialog = null;
        try
        {
            var guid = new Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7");
            dialog = (IFileOpenDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(guid)!)!;
            dialog.GetOptions(out uint options);
            dialog.SetOptions(options & ~FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM | FOS_FILEMUSTEXIST | FOS_ALLOWMULTISELECT | FOS_PATHMUSTEXIST);
            dialog.SetTitle(title ?? Services.I18nService.Text("PickFoldersDefault"));
            if (dialog.Show(ownerHwnd) != 0) return new List<string>();

            var paths = new List<string>();
            if (dialog.GetResults(out IShellItemArray? items) == 0 && items != null)
            {
                uint count = 0;
                items.GetCount(out count);
                for (uint i = 0; i < count; i++)
                {
                    IShellItem? item = null;
                    items.GetItemAt(i, out item);
                    if (item != null)
                    {
                        if (item.GetDisplayName(SIGDN_FILESYSPATH, out IntPtr namePtr) == 0 && namePtr != IntPtr.Zero)
                        {
                            var path = Marshal.PtrToStringUni(namePtr);
                            Marshal.FreeCoTaskMem(namePtr);
                            if (!string.IsNullOrWhiteSpace(path)) paths.Add(path);
                        }
                        Marshal.ReleaseComObject(item);
                    }
                }
                Marshal.ReleaseComObject(items);
            }
            return paths;
        }
        catch
        {
            return new List<string>();
        }
        finally
        {
            if (dialog != null) Marshal.ReleaseComObject(dialog);
        }
    }

    public static string? SaveJsonFile(IntPtr ownerHwnd, string defaultFileName)
    {
        IFileSaveDialog? dialog = null;
        try
        {
            var clsid = new Guid("C0B4E2F3-BA21-4773-8DBA-335EC946EB8B");
            dialog = (IFileSaveDialog)Activator.CreateInstance(Type.GetTypeFromCLSID(clsid)!)!;
            dialog.GetOptions(out uint options);
            dialog.SetOptions(options | FOS_FORCEFILESYSTEM | FOS_PATHMUSTEXIST | FOS_OVERWRITEPROMPT);
            dialog.SetTitle(Services.I18nService.Text("SavePresetDialog"));
            dialog.SetDefaultExtension("json");
            dialog.SetFileName(defaultFileName);
            if (dialog.Show(ownerHwnd) != 0) return null;

            if (dialog.GetResult(out IShellItem? item) == 0 && item != null)
            {
                if (item.GetDisplayName(SIGDN_FILESYSPATH, out IntPtr namePtr) == 0 && namePtr != IntPtr.Zero)
                {
                    var path = Marshal.PtrToStringUni(namePtr);
                    Marshal.FreeCoTaskMem(namePtr);
                    Marshal.ReleaseComObject(item);
                    return path;
                }
            }
            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            if (dialog != null) Marshal.ReleaseComObject(dialog);
        }
    }

    [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog
    {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
        void SetFileTypeIndex(uint iFileType);
        void GetFileTypeIndex(out uint piFileType);
        void Advise(IntPtr pfde, out uint pdwCookie);
        void Unadvise(uint dwCookie);
        void SetOptions(uint fos);
        void GetOptions(out uint pfos);
        void SetDefaultFolder(IShellItem psi);
        void SetFolder(IShellItem psi);
        void GetFolder(out IShellItem ppsi);
        void GetCurrentSelection(out IShellItem ppsi);
        void SetFileName(string pszName);
        void GetFileName(out string pszName);
        void SetTitle(string pszTitle);
        void SetOkButtonLabel(string pszText);
        void SetFileNameLabel(string pszLabel);
        void GetResult(out IShellItem ppsi);
        void AddPlace(IShellItem psi, int fdap);
        void SetDefaultExtension(string pszDefaultExtension);
        void Close(int hr);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr pFilter);
        [PreserveSig] int GetResults(out IShellItemArray ppenum);
        void GetSelectedItems(out IShellItemArray ppsai);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        [PreserveSig] int GetDisplayName(uint sigdnName, out IntPtr ppszName);
        void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
        void Compare(IShellItem psi, uint hint, out int piOrder);
    }

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppvOut);
        void GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);
        void GetPropertyDescriptionList(ref Guid keyType, ref Guid riid, out IntPtr ppv);
        void GetAttributes(int dwAttribFlags, uint sfgaoMask, out uint psfgaoAttribs);
        void GetCount(out uint pdwNumItems);
        void GetItemAt(uint dwIndex, out IShellItem ppsi);
        void EnumItems(out IntPtr ppenum);
    }

    [ComImport, Guid("84bccd23-5fde-4cdb-aea4-af64b83d78ab"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileSaveDialog
    {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
        void SetFileTypeIndex(uint iFileType);
        void GetFileTypeIndex(out uint piFileType);
        void Advise(IntPtr pfde, out uint pdwCookie);
        void Unadvise(uint dwCookie);
        void SetOptions(uint fos);
        void GetOptions(out uint pfos);
        void SetDefaultFolder(IShellItem psi);
        void SetFolder(IShellItem psi);
        void GetFolder(out IShellItem ppsi);
        void GetCurrentSelection(out IShellItem ppsi);
        void SetFileName(string pszName);
        void GetFileName(out string pszName);
        void SetTitle(string pszTitle);
        void SetOkButtonLabel(string pszText);
        void SetFileNameLabel(string pszLabel);
        [PreserveSig] int GetResult(out IShellItem ppsi);
        void AddPlace(IShellItem psi, int fdap);
        void SetDefaultExtension(string pszDefaultExtension);
        void Close(int hr);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr pFilter);
        void SetSaveAsItem(IShellItem psi);
        void SetProperties(IntPtr pStore);
        void SetCollectedProperties(IntPtr pList, int fAppendDefault);
        void GetProperties(out IntPtr ppStore);
        void ApplyProperties(IShellItem psi, IntPtr pStore, IntPtr hwnd, IntPtr pSink);
    }
}
