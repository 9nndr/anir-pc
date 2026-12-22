using static AnirPC.I18n;
using static AnirPC.I18n;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace AnirPC
{
    static class PackageFirewall
    {
        const string Group="ANIR PC - Packaged Application Blocks";
        const string Prefix="ANIRPC-PKG-v1-";
        sealed class Rule { public string Name {get;set;} public string Package {get;set;} }
        public static Dictionary<string,int> ReadAll()
        {
            var result=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            string json=PS.Run("$rows=@(Get-NetFirewallRule -Group '"+Group+"' -ErrorAction SilentlyContinue | Where-Object {$_.Name -like '"+Prefix+"*' -and $_.Action -eq 'Block' -and $_.Enabled -eq 'True'} | ForEach-Object { $a=$_ | Get-NetFirewallApplicationFilter; [pscustomobject]@{Name=$_.Name;Package=$a.Package} }); ConvertTo-Json -InputObject $rows -Compress");
            foreach(var rule in new JavaScriptSerializer().Deserialize<Rule[]>(json)??new Rule[0])
            {
                if(rule.Package==null||rule.Name==null) continue;
                int dir=rule.Name==Prefix+rule.Package+"-1"?1:rule.Name==Prefix+rule.Package+"-2"?2:0;
                if(dir==0) continue;
                result.TryGetValue(rule.Package,out int old); result[rule.Package]=old|dir;
            }
            return result;
        }
        public static void Set(string sid,bool block)
        {
            if(!Elevation.HasAdmin) throw new UnauthorizedAccessException();
            if(string.IsNullOrEmpty(sid)||!Regex.IsMatch(sid,@"^S-1-15-2(?:-[0-9]{1,10}){7}$",RegexOptions.IgnoreCase)) throw new ArgumentException("Invalid package SID.");
            if(block&&!Firewall.Active()) throw new InvalidOperationException(Tr("جدار الحماية مش مفعّل لاتصالك أو سياسة الجهاز تمنع القواعد المحلية."));
            var state=ReadAll(); state.TryGetValue(sid,out var old);
            string code="$sid=$env:ANIRPC_INPUT; $prefix='"+Prefix+"'; $group='"+Group+"'; $new=@(); try { ";
            foreach(int dir in new[]{1,2})
            {
                if(block==( (old&dir)!=0 )) continue;
                string name="$prefix + $sid + '-"+dir.ToString(CultureInfo.InvariantCulture)+"'";
                if(block) code+="$n="+name+"; New-NetFirewallRule -Name $n -DisplayName $n -Group $group -Package $sid -Direction "+(dir==1?"Inbound":"Outbound")+" -Action Block -Profile Any -Enabled True | Out-Null; $new+=$n; ";
                else code+="$n="+name+"; Remove-NetFirewallRule -Name $n; ";
            }
            code+="} catch { foreach($n in $new) { Remove-NetFirewallRule -Name $n -ErrorAction SilentlyContinue }; throw }";
            PS.Run(code,sid);
            ReadAll().TryGetValue(sid,out int now);
            if(now!=(block?3:0)) throw new InvalidOperationException(Tr("القواعد ما ظهرتش بالحالة المطلوبة. حدّث القائمة."));
        }
    }
}
