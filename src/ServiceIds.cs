using System;
using System.IO;
using System.Text.RegularExpressions;

namespace LocalServiceManager {
    internal static class ServiceIds {
        internal static string Suggest(string name) {
            if(String.IsNullOrWhiteSpace(name))return "";
            string value=Regex.Replace(name.Trim().ToLowerInvariant(),"[^a-z0-9]+","-").Trim('-');
            if(value.Length==0)value="service-"+Discovery.Hash(name.Trim()).Substring(0,8);
            if(!Char.IsLetter(value[0])||Regex.IsMatch(value,@"^(?:ui|con|prn|aux|nul|com[1-9]|lpt[1-9])$"))value="service-"+value;
            value=value.Substring(0,Math.Min(value.Length,48)).TrimEnd('-');
            string candidate=value;
            for(int suffix=2;File.Exists(Paths.ConfigFile(candidate));suffix++) {
                string end="-"+suffix;
                candidate=value.Substring(0,Math.Min(value.Length,48-end.Length)).TrimEnd('-')+end;
            }
            return candidate;
        }
    }
}
