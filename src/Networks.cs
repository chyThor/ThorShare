// SPDX-License-Identifier: GPL-3.0-only
// Copyright (C) 2026 chyThor and ThorShare contributors
using System;
using System.Collections.Generic;
using System.Linq;
using System.Management;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using Windows.Networking.NetworkOperators;
using Windows.Security.Authorization.AppCapabilityAccess;
using Connectivity=Windows.Networking.Connectivity;

[assembly:System.Reflection.AssemblyVersion("1.7.1.0")]
[assembly:System.Reflection.AssemblyFileVersion("1.7.1.0")]
[assembly:System.Reflection.AssemblyCopyright("Copyright (C) 2026 chyThor and ThorShare contributors")]

internal static partial class Host {
    internal sealed class Link {
        public string Adapter, Address;
        public int Prefix;
        public bool Wifi, Hotspot;
        internal Guid NetworkId;
        public string Cidr => Address+"/"+Prefix;
        public string Key => Adapter+"|"+Cidr+(Hotspot?"|hotspot":"");
        // A network can change while the adapter, address and prefix stay
        // identical. Windows can also report a profile late or momentarily
        // omit it. Retain the first known identity for this live binding only.
        internal bool MatchesNetwork(Link current){
            if(current==null||current.Key!=Key)return false;
            if(NetworkId==Guid.Empty)NetworkId=current.NetworkId;
            return current.NetworkId==Guid.Empty||NetworkId==current.NetworkId;
        }
    }
    internal static int PrefixLength(IPAddress address,IPAddress mask){
        if(address?.AddressFamily!=AddressFamily.InterNetwork || mask?.AddressFamily!=AddressFamily.InterNetwork)return 0;
        var a=address.GetAddressBytes();var m=mask.GetAddressBytes();
        if(a[0]==0 || a[0]>=224 || a[0]==127 || (a[0]==169 && a[1]==254))return 0;
        int bits=0;bool zero=false,network=true,broadcast=true;
        for(int i=0;i<4;i++){
            int host=a[i]&(~m[i]&255);
            network &= host==0;broadcast &= host==255-m[i];
            for(int bit=128;bit>0;bit>>=1){
                if((m[i]&bit)==0)zero=true;
                else if(zero)return 0;
                else bits++;
            }
        }
        return bits>=8 && bits<=30 && !network && !broadcast?bits:0;
    }
    // Use the Windows driver class, never a localized connection name or a device-specific ID.
    internal enum AdapterRole { Ignore, Ethernet, Wifi, HotspotCandidate }
    internal static AdapterRole Role(int type,bool hardware,bool isVirtual,bool hidden,string component,string pnp){
        if(hardware&&!isVirtual&&!hidden)
            return type==6?AdapterRole.Ethernet:type==71?AdapterRole.Wifi:AdapterRole.Ignore;
        if(type!=71||hardware||!isVirtual)return AdapterRole.Ignore;
        // The component is either a bare driver token or {class}\token.
        // A PnP path can also contain a trailing instance ID. Ignore the instance.
        bool WindowsWifi(string id){
            var parts=(id??"").Split('\\');
            if(parts.Length>1&&!Guid.TryParse(parts[0],out _))return false;
            var token=parts.Length>1?parts[1]:parts[0];
            return string.Equals(token,"vwifimp_wfd",StringComparison.OrdinalIgnoreCase)
                ||string.Equals(token,"vwifimp_sap",StringComparison.OrdinalIgnoreCase);
        }
        return WindowsWifi(component)||WindowsWifi(pnp)
            ?AdapterRole.HotspotCandidate:AdapterRole.Ignore;
    }
    internal static bool PrivatePrefix(IPAddress address,int bits){
        if(address.AddressFamily!=AddressFamily.InterNetwork||bits<8||bits>30)return false;
        var a=address.GetAddressBytes();
        return a[0]==10 || (bits>=12&&a[0]==172&&a[1]>=16&&a[1]<=31)
            || (bits>=16&&a[0]==192&&a[1]==168);
    }
    internal static Link LinkFor(AdapterRole role,Guid adapter,IPAddress address,IPAddress mask,bool gateway){
        if(role==AdapterRole.Ignore)return null;
        int bits=PrefixLength(address,mask);
        bool hosted=role==AdapterRole.HotspotCandidate;
        if(bits==0||hosted&&(gateway||!PrivatePrefix(address,bits)))return null;
        return new Link{Adapter=adapter.ToString("D"),Address=address.ToString(),Prefix=bits,
            Wifi=role!=AdapterRole.Ethernet,Hotspot=hosted};
    }
    // Check only. Never prompt for location access or change Windows settings.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool WifiControlAllowed(){
        return AppCapability.Create("wiFiControl").CheckAccess()==AppCapabilityAccessStatus.Allowed;
    }
    // The OS, not an adapter's name or address, tells us whether it is hosting a hotspot.
    // Enter this path only for a live Windows virtual Wi-Fi interface. No scan, configuration,
    // client list, SSID or Wi-Fi credentials are needed.
    [MethodImpl(MethodImplOptions.NoInlining)]
    static bool MobileHotspotOn(IReadOnlyList<Connectivity.ConnectionProfile> profiles){
        // AppCapability was introduced in Windows 10 1903. Keep older WinRT projections lazy.
        if(Windows.Foundation.Metadata.ApiInformation.IsTypePresent(
            "Windows.Security.Authorization.AppCapabilityAccess.AppCapability")&&!WifiControlAllowed())return false;
        foreach(var profile in profiles){
            try{
                if(profile.GetNetworkConnectivityLevel()==Connectivity.NetworkConnectivityLevel.None)continue;
                var manager=NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile);
                if(manager?.TetheringOperationalState==TetheringOperationalState.On)return true;
            }catch(Exception){ /* A VPN or a policy-restricted profile may not support tethering. */ }
        }
        return false;
    }
    internal static Link[] SelectLinks(List<Link> candidates,Func<bool> hotspotOn){
        var hosted=candidates.Where(n=>n.Hotspot).ToArray();
        bool allowHost=false;
        if(hosted.Length==1){
            try{allowHost=hotspotOn();}
            catch(Exception e){Log("mobile hotspot state: "+e.GetType().Name);}
        }
        // A duplicate address cannot be pinned to a unique interface. Fail closed.
        return candidates.GroupBy(a=>a.Address).Where(g=>g.Count()==1).Select(g=>g.First())
            .Where(a=>!a.Hotspot||allowHost).OrderBy(a=>a.Key,StringComparer.Ordinal).ToArray();
    }
    internal static void AssignNetworkIds(Link[] links,IEnumerable<(string Adapter,Guid Id)> ids){
        var byAdapter=ids.Where(p=>p.Id!=Guid.Empty).ToLookup(p=>p.Adapter,p=>p.Id);
        foreach(var link in links){
            var unique=byAdapter[link.Adapter].Distinct().Take(2).ToArray();
            link.NetworkId=unique.Length==1?unique[0]:Guid.Empty;
        }
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    static Link[] WithNetworkProfiles(List<Link> candidates){
        var profiles=Connectivity.NetworkInformation.GetConnectionProfiles();
        var selected=SelectLinks(candidates,()=>MobileHotspotOn(profiles));
        var adapters=new HashSet<string>(selected.Select(l=>l.Adapter));
        var ids=new List<(string Adapter,Guid Id)>();
        foreach(var profile in profiles){
            try{
                var adapter=profile.NetworkAdapter;
                if(adapter==null)continue;
                var id=adapter.NetworkAdapterId.ToString("D");
                if(!adapters.Contains(id)||profile.GetNetworkConnectivityLevel()==Connectivity.NetworkConnectivityLevel.None)continue;
                // NetworkItem identifies the connected network, not the NIC.
                // Do not fetch names, SSIDs or credentials, or persist identifiers.
                ids.Add((id,adapter.NetworkItem?.NetworkId??Guid.Empty));
            }catch(Exception){ /* A profile can disappear during enumeration. */ }
        }
        AssignNetworkIds(selected,ids);
        return selected;
    }
    internal static Dictionary<Guid,AdapterRole> AdapterRoles(){
        var roles=new Dictionary<Guid,AdapterRole>();
        using(var query=new ManagementObjectSearcher(@"root\StandardCimv2",
            "SELECT InterfaceGuid, InterfaceType, HardwareInterface, Virtual, Hidden, ComponentID, PnPDeviceID FROM MSFT_NetAdapter WHERE InterfaceType = 6 OR InterfaceType = 71")){
            // Windows marks its Wi-Fi Direct and SoftAP miniports NCF_HIDDEN.
            // A WHERE Hidden=TRUE clause alone cannot make this WMI provider return them.
            query.Options.Context.Add("IncludeHidden",true);
            using(var rows=query.Get()){
                foreach(ManagementObject row in rows)using(row){
                    Guid id;
                    if(!Guid.TryParse(row["InterfaceGuid"] as string,out id)
                       ||!(row["HardwareInterface"] is bool hardware)||!(row["Virtual"] is bool virt)
                       ||!(row["Hidden"] is bool hidden))continue;
                    var role=Role(Convert.ToInt32(row["InterfaceType"]),hardware,virt,hidden,
                        row["ComponentID"] as string,row["PnPDeviceID"] as string);
                    if(role!=AdapterRole.Ignore)roles[id]=role;
                }
            }
        }
        return roles;
    }
    // Intersect the supported adapter classes with current preferred unicast addresses.
    public static Link[] Networks(){
        var links=new List<Link>();
        try {
            var roles=AdapterRoles();
            foreach(var n in NetworkInterface.GetAllNetworkInterfaces()){
                Guid id;AdapterRole role;
                if(n.OperationalStatus!=OperationalStatus.Up||!Guid.TryParse(n.Id,out id)||!roles.TryGetValue(id,out role))continue;
                try{
                    var props=n.GetIPProperties();
                    bool gateway=role==AdapterRole.HotspotCandidate&&props.GatewayAddresses.Any(
                        g=>g.Address.AddressFamily==AddressFamily.InterNetwork&&!g.Address.Equals(IPAddress.Any));
                    foreach(var a in props.UnicastAddresses){
                        if(a.Address.AddressFamily!=AddressFamily.InterNetwork||a.DuplicateAddressDetectionState!=DuplicateAddressDetectionState.Preferred)continue;
                        var link=LinkFor(role,id,a.Address,a.IPv4Mask,gateway);
                        if(link!=null)links.Add(link);
                    }
                }catch(NetworkInformationException){continue;}
            }
        }catch(Exception e){Log("adapter query: "+e.GetType().Name);}
        if(links.Count==0)return Array.Empty<Link>();
        try{return WithNetworkProfiles(links);}
        catch(Exception){
            // An optional WinRT query must not disable ordinary wired or Wi-Fi links.
            return SelectLinks(links,()=>false);
        }
    }
    public static string LabelFor(Link[] links){
        bool wifi=links.Any(a=>a.Wifi&&!a.Hotspot),wired=links.Any(a=>!a.Wifi);
        if(links.Any(a=>a.Hotspot))
            return wifi&&wired?"有线、Wi-Fi、热点":wifi?"Wi-Fi + 热点":wired?"有线 + 热点":"移动热点";
        return wifi&&wired?"以太网 + Wi-Fi":wifi?"Wi-Fi":wired?"以太网":"等待网络";
    }
    public static bool NetworkOK(){return Networks().Length>0;}
    static dynamic Firewall(){return Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));}
    static string RuleName(string proto){return "ThorShare 1.7 - "+proto;}
    internal static dynamic LocalRule(string proto){
        dynamic rule=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"));
        rule.Name=RuleName(proto);
        rule.Description="Thor 华为分享 · 仅限直连局域网";
        rule.ApplicationName=Receiver;
        rule.Profiles=7;
        rule.Direction=1;
        rule.Protocol=proto=="UDP"?17:6;
        rule.LocalPorts=proto=="UDP"?"5684":"38790-38792";
        rule.RemoteAddresses="LocalSubnet";
        rule.InterfaceTypes="LAN,Wireless";
        rule.Action=1;
        rule.EdgeTraversal=false;
        rule.Enabled=true;
        return rule;
    }
    internal static bool Matches(dynamic r,string proto){
        return string.Equals((string)r.ApplicationName,Receiver,StringComparison.OrdinalIgnoreCase)
            &&r.Enabled && !r.EdgeTraversal && r.Profiles==7 && r.Direction==1 && r.Action==1
            &&string.Equals((string)r.RemoteAddresses,"LocalSubnet",StringComparison.OrdinalIgnoreCase)
            &&string.Equals((string)r.InterfaceTypes,"Lan,Wireless",StringComparison.OrdinalIgnoreCase)
            &&r.Protocol==(proto=="UDP"?17:6) && r.LocalPorts==(proto=="UDP"?"5684":"38790-38792");
    }
    static readonly string[] protocols={"UDP","TCP"};
    public static bool RulesOK(){
        try{
            dynamic fw=Firewall();
            foreach(string proto in protocols)if(!Matches(fw.Rules.Item(RuleName(proto)),proto))return false;
            return true;
        }catch{return false;}
    }
    // Only the explicit UAC action reaches this path. No network data or user paths are accepted as arguments.
    public static int FirewallAction(bool remove){
        if(!Admin)return 5;
        var created=new List<string>();
        try{
            dynamic rules=Firewall().Rules;
            foreach(string proto in protocols){
                dynamic rule=null;
                try{rule=rules.Item(RuleName(proto));}catch(System.IO.FileNotFoundException){}
                if(rule!=null && !Matches(rule,proto))throw new Exception("同名规则属于其他目录或已修改。请先从原目录移除规则。");
                if(remove){
                    if(rule!=null)rules.Remove(RuleName(proto));
                }else if(rule==null){
                    rules.Add(LocalRule(proto));created.Add(RuleName(proto));
                }
            }
            if(!remove && !RulesOK())throw new Exception("无法确认防火墙权限。");
            return 0;
        }catch(Exception e){
            foreach(var name in created)try{Firewall().Rules.Remove(name);}catch{}
            MessageBox.Show(e.Message,"Thor 华为分享");return 1;
        }
    }
    public static bool EnsureAccess(){
        if(RulesOK())return true;
        if(MessageBox.Show("允许在有线、Wi-Fi 和本机移动热点内查找设备并收发文件？\n\nWindows 将请求一次管理员授权，仅为本目录的传输程序添加本地子网规则。请确认这些网络均可信。","Thor 华为分享",MessageBoxButtons.OKCancel,MessageBoxIcon.Information)!=DialogResult.OK)return false;
        try{
            using(var proc=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--install-firewall"){UseShellExecute=true,Verb="runas"})){
                proc.WaitForExit();return proc.ExitCode==0&&RulesOK();
            }
        }catch{return false;}
    }
}
