using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Island.App.Providers;

namespace Island.Mac;

/// <summary>Remember the verified Jira login in the user's macOS login keychain.</summary>
internal static class JiraCredentialVault
{
    private static readonly KeychainValue Value = new("com.myjianglai.windowsisland.jira", JiraClient.Site);
    public static JiraCredentials? Read() => Value.Read<JiraCredentials>();
    public static void Save(JiraCredentials credentials) => Value.Save(credentials);
    public static void Delete() => Value.Delete();
}

internal sealed class KeychainValue(string service, string account)
{
    private const string Security = "/System/Library/Frameworks/Security.framework/Security";
    private readonly byte[] Service = Encoding.UTF8.GetBytes(service);
    private readonly byte[] Account = Encoding.UTF8.GetBytes(account);
    private const int NotFound = -25300;

    public T? Read<T>() where T : class
    {
        RequireMac();
        int status = Find(IntPtr.Zero,(uint)Service.Length,Service,(uint)Account.Length,Account,out uint length,out var data,out var item);
        if(status==NotFound)return null;
        Check(status);
        byte[] bytes=new byte[checked((int)length)];
        try { Marshal.Copy(data,bytes,0,bytes.Length); return JsonSerializer.Deserialize<T>(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes);FreeContent(IntPtr.Zero,data);if(item!=IntPtr.Zero)Release(item); }
    }
    public void Save<T>(T credentials) where T : class
    {
        RequireMac();
        byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(credentials);
        IntPtr item=IntPtr.Zero,data=IntPtr.Zero;
        try
        {
            int status=Find(IntPtr.Zero,(uint)Service.Length,Service,(uint)Account.Length,Account,out _,out data,out item);
            if(status==NotFound)Check(Add(IntPtr.Zero,(uint)Service.Length,Service,(uint)Account.Length,Account,(uint)bytes.Length,bytes,out item));
            else { Check(status);Check(Modify(item,IntPtr.Zero,(uint)bytes.Length,bytes)); }
        }
        finally {CryptographicOperations.ZeroMemory(bytes);if(data!=IntPtr.Zero)FreeContent(IntPtr.Zero,data);if(item!=IntPtr.Zero)Release(item);}
    }
    public void Delete()
    {
        RequireMac();
        int status=Find(IntPtr.Zero,(uint)Service.Length,Service,(uint)Account.Length,Account,out _,out var data,out var item);
        if(status==NotFound)return;
        Check(status);
        try{Check(DeleteItem(item));}finally{if(data!=IntPtr.Zero)FreeContent(IntPtr.Zero,data);if(item!=IntPtr.Zero)Release(item);}
    }
    private static void RequireMac(){if(!OperatingSystem.IsMacOS())throw new PlatformNotSupportedException();}
    private static void Check(int status){if(status!=0)throw new IOException($"无法访问 macOS 登录钥匙串（{status}），请检查系统授权。");}
    [DllImport(Security,EntryPoint="SecKeychainFindGenericPassword")] private static extern int Find(IntPtr chain,uint serviceLength,byte[] service,uint accountLength,byte[] account,out uint length,out IntPtr data,out IntPtr item);
    [DllImport(Security,EntryPoint="SecKeychainAddGenericPassword")] private static extern int Add(IntPtr chain,uint serviceLength,byte[] service,uint accountLength,byte[] account,uint length,byte[] data,out IntPtr item);
    [DllImport(Security,EntryPoint="SecKeychainItemModifyAttributesAndData")] private static extern int Modify(IntPtr item,IntPtr attributes,uint length,byte[] data);
    [DllImport(Security,EntryPoint="SecKeychainItemFreeContent")] private static extern int FreeContent(IntPtr attributes,IntPtr data);
    [DllImport(Security,EntryPoint="SecKeychainItemDelete")] private static extern int DeleteItem(IntPtr item);
    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation",EntryPoint="CFRelease")] private static extern void Release(IntPtr item);
}
