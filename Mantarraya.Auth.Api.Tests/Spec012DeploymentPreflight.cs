using System.Net.Http.Headers;
using System.Text.Json;
using System.Xml.Linq;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Configuration;

internal static class Spec012DeploymentPreflight
{
    private static string _resource="",_tenant="";
    internal static async Task<int> RunAsync()
    {
        try
        {
            var profile=XDocument.Load("API/Mantarraya.Auth.Api/Properties/PublishProfiles/mantarraya-auth-api-test - Web Deploy.pubxml");
            var resource=profile.Descendants().Single(n=>n.Name.LocalName=="ResourceId").Value;
            _resource=resource;
            var site=profile.Descendants().Single(n=>n.Name.LocalName=="SiteUrlToLaunchAfterPublish").Value;
            if(!resource.EndsWith("/providers/Microsoft.Web/sites/mantarraya-auth-api-test",StringComparison.OrdinalIgnoreCase)||
                new Uri(site).Host!="mantarraya-auth-api-test-h0h3aqepcjfpg5gv.canadacentral-01.azurewebsites.net")throw new InvalidOperationException("TARGET_NOT_APPROVED");
            var tenantFile="API/Mantarraya.Auth.Api/bin/spec012-target-tenant.txt";
            if(File.Exists(tenantFile)&&Guid.TryParse(File.ReadAllText(tenantFile),out var cachedTenant))_tenant=cachedTenant.ToString("D");
            using var ct=new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var initialOptions=new DefaultAzureCredentialOptions{ExcludeInteractiveBrowserCredential=true,ExcludeManagedIdentityCredential=true};if(_tenant!="")initialOptions.AdditionallyAllowedTenants.Add(_tenant);
            var credential=new DefaultAzureCredential(initialOptions);
            var token=await credential.GetTokenAsync(new TokenRequestContext(["https://management.azure.com/.default"],tenantId:_tenant==""?null:_tenant),ct.Token);
            using var client=new HttpClient{Timeout=TimeSpan.FromSeconds(15)};
            using var request=new HttpRequestMessage(HttpMethod.Get,"https://management.azure.com"+resource+"?api-version=2022-03-01");
            request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token.Token);
            using var response=await client.SendAsync(request,ct.Token);
            Console.WriteLine("SPEC012_AZURE_READONLY_PREFLIGHT HTTP="+(int)response.StatusCode);
            if(!response.IsSuccessStatusCode)
            {
                using var error=JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct.Token));
                if(error.RootElement.TryGetProperty("error",out var e)&&e.TryGetProperty("code",out var code))
                {
                    Console.WriteLine("AZURE_ERROR_CODE="+code.GetString());
                    if(code.GetString()=="InvalidAuthenticationTokenTenant")
                    {
                        var challenge=string.Join(" ",response.Headers.WwwAuthenticate.Select(x=>x.ToString()));
                        var match=System.Text.RegularExpressions.Regex.Match(challenge,@"https://(?:login\.windows\.net|login\.microsoftonline\.com)/([0-9a-fA-F-]{36})");
                        if(match.Success)
                        {
                            var tenant=match.Groups[1].Value;
                            _tenant=tenant;
                            var options=new DefaultAzureCredentialOptions{ExcludeInteractiveBrowserCredential=true,ExcludeManagedIdentityCredential=true};options.AdditionallyAllowedTenants.Add(tenant);
                            var alternate=new DefaultAzureCredential(options);
                            var alternateToken=await alternate.GetTokenAsync(new TokenRequestContext(["https://management.azure.com/.default"],tenantId:tenant),ct.Token);
                            using var retry=new HttpRequestMessage(HttpMethod.Get,request.RequestUri);retry.Headers.Authorization=new("Bearer",alternateToken.Token);
                            using var result=await client.SendAsync(retry,ct.Token);
                            Console.WriteLine("SPEC012_AZURE_RESOURCE_TENANT_RETRY HTTP="+(int)result.StatusCode+" read-only");
                            if(result.IsSuccessStatusCode){await File.WriteAllTextAsync(tenantFile,tenant,ct.Token);return 0;}
                        }
                    }
                }
                Console.WriteLine("TOKEN_CURRENT_BY_LOCAL_CLOCK="+(token.ExpiresOn>DateTimeOffset.UtcNow));
                return 2;
            }
            using var data=JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct.Token));
            var properties=data.RootElement.GetProperty("properties");
            Console.WriteLine(JsonSerializer.Serialize(new{Target="mantarraya-auth-api-test",State=properties.GetProperty("state").GetString(),Host=properties.GetProperty("defaultHostName").GetString(),mode="read-only no-deployment no-secret-output"}));return 0;
        }
        catch(Exception ex){Console.WriteLine("SPEC012_AZURE_PREFLIGHT_BLOCKED TYPE="+ex.GetType().Name+" no-token-or-secret-output");return 2;}
    }

    internal static async Task<int> DeployAsync(bool recoverOwnMaintenance=false)
    {
        if(await RunAsync()!=0)return 2;
        var backup=new Dictionary<string,byte[]>();var written=new List<string>();var offline=false;HttpClient? kudu=null;
        try
        {
            var options=new DefaultAzureCredentialOptions{ExcludeInteractiveBrowserCredential=true,ExcludeManagedIdentityCredential=true};
            if(_tenant!="")options.AdditionallyAllowedTenants.Add(_tenant);
            var credential=new DefaultAzureCredential(options);
            using var budget=new CancellationTokenSource(TimeSpan.FromMinutes(3));var ct=budget.Token;
            var token=await credential.GetTokenAsync(new TokenRequestContext(["https://management.azure.com/.default"],tenantId:_tenant==""?null:_tenant),ct);
            using var arm=new HttpClient{BaseAddress=new("https://management.azure.com"),Timeout=TimeSpan.FromSeconds(25)};arm.DefaultRequestHeaders.Authorization=new("Bearer",token.Token);
            async Task<JsonDocument> Configuration(string suffix)
            {
                using var result=await arm.PostAsync(_resource+suffix+"?api-version=2022-03-01",new StringContent("{}",System.Text.Encoding.UTF8,"application/json"),ct);
                if(!result.IsSuccessStatusCode)throw new InvalidOperationException("AZURE_CONFIGURATION_HTTP_"+(int)result.StatusCode);
                return JsonDocument.Parse(await result.Content.ReadAsStringAsync(ct));
            }
            using var settings=await Configuration("/config/appsettings/list");
            using var connectionSettings=await Configuration("/config/connectionstrings/list");
            var properties=settings.RootElement.GetProperty("properties");
            string? Setting(params string[] names){foreach(var name in names)foreach(var property in properties.EnumerateObject())if(string.Equals(property.Name,name,StringComparison.OrdinalIgnoreCase)&&property.Value.ValueKind==JsonValueKind.String)return property.Value.GetString();return null;}
            if(Setting("WEBSITE_RUN_FROM_PACKAGE") is {Length:>0} package&&package!="0")throw new InvalidOperationException("RUN_FROM_PACKAGE_REQUIRES_PACKAGE_DEPLOYMENT");
            if(string.Equals(Setting("KioskDeviceNotifications__Enabled","KioskDeviceNotifications:Enabled"),"true",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("WORKER_ALREADY_ENABLED_REQUIRES_REVIEW");
            using var publishing=await Configuration("/config/publishingcredentials/list");var p=publishing.RootElement.GetProperty("properties");
            var profile=XDocument.Load("API/Mantarraya.Auth.Api/Properties/PublishProfiles/mantarraya-auth-api-test - Web Deploy.pubxml");
            var raw=profile.Descendants().Single(n=>n.Name.LocalName=="MSDeployServiceURL").Value;
            var endpoint=new Uri(raw.StartsWith("https://",StringComparison.OrdinalIgnoreCase)?raw:"https://"+raw);
            if(!endpoint.Host.StartsWith("mantarraya-auth-api-test-h0h3aqepcjfpg5gv.scm.",StringComparison.OrdinalIgnoreCase)||!endpoint.Host.EndsWith(".azurewebsites.net",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("SCM_TARGET_NOT_APPROVED");
            kudu=new HttpClient{BaseAddress=new Uri(endpoint.GetLeftPart(UriPartial.Authority)),Timeout=TimeSpan.FromSeconds(25)};
            kudu.DefaultRequestHeaders.Authorization=new("Basic",Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(p.GetProperty("publishingUserName").GetString()+":"+p.GetProperty("publishingPassword").GetString())));
            async Task<byte[]?> Read(string name,bool optional=false)
            {
                using var result=await kudu.GetAsync("/api/vfs/site/wwwroot/"+name,ct);
                if(result.StatusCode==System.Net.HttpStatusCode.Unauthorized)
                {
                    kudu.DefaultRequestHeaders.Authorization=new("Bearer",token.Token);
                    using var alternate=await kudu.GetAsync("/api/vfs/site/wwwroot/"+name,ct);
                    if(optional&&alternate.StatusCode==System.Net.HttpStatusCode.NotFound)return null;
                    if(!alternate.IsSuccessStatusCode)throw new InvalidOperationException("SCM_READ_HTTP_"+(int)alternate.StatusCode);
                    return await alternate.Content.ReadAsByteArrayAsync(ct);
                }
                if(optional&&result.StatusCode==System.Net.HttpStatusCode.NotFound)return null;
                if(!result.IsSuccessStatusCode)throw new InvalidOperationException("SCM_READ_HTTP_"+(int)result.StatusCode);
                return await result.Content.ReadAsByteArrayAsync(ct);
            }
            var localRoot="API/Mantarraya.Auth.Api/bin/Release/net8.0/";
            var dependencies=await Read("Mantarraya.Auth.Api.deps.json");
            using(var remote=JsonDocument.Parse(dependencies!))using(var local=JsonDocument.Parse(File.ReadAllBytes(localRoot+"Mantarraya.Auth.Api.deps.json")))
            {
                var remoteLibraries=remote.RootElement.GetProperty("libraries").EnumerateObject().Select(x=>x.Name).Order().ToArray();
                var localLibraries=local.RootElement.GetProperty("libraries").EnumerateObject().Select(x=>x.Name).Order().ToArray();
                if(localLibraries.Except(remoteLibraries).Any())
                {
                    Console.WriteLine(JsonSerializer.Serialize(new{Added=localLibraries.Except(remoteLibraries).ToArray(),Removed=remoteLibraries.Except(localLibraries).ToArray(),mode="dependency-metadata-only no-files-written"}));
                    throw new InvalidOperationException("REMOTE_DEPENDENCIES_DIFFER_REQUIRE_PACKAGE_REVIEW");
                }
                if(remoteLibraries.Except(localLibraries).Any())Console.WriteLine("SPEC012_REMOTE_DEPENDENCY_SUPERSET_COMPATIBLE required-versions-present runtime-files-preserved");
            }
            var webEnvironment=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            using(var runtime=await kudu.GetAsync("/api/environment",ct))
            {
                if(runtime.IsSuccessStatusCode)
                {
                    using var variables=JsonDocument.Parse(await runtime.Content.ReadAsStringAsync(ct));
                    if(variables.RootElement.TryGetProperty("environment_variables",out var values)&&values.ValueKind==JsonValueKind.Object)
                    {
                        foreach(var variable in values.EnumerateObject())if(variable.Value.ValueKind==JsonValueKind.String)webEnvironment[variable.Name]=variable.Value.GetString()!;
                    }
                    else if(variables.RootElement.TryGetProperty("environment_variables",out values)&&values.ValueKind==JsonValueKind.Array)
                    {
                        foreach(var variable in values.EnumerateArray())
                        {
                            if(variable.ValueKind==JsonValueKind.String)
                            {
                                var line=variable.GetString()!;var separator=line.IndexOf('=');if(separator>0)webEnvironment[line[..separator]]=line[(separator+1)..];
                            }
                            else if(variable.ValueKind==JsonValueKind.Object&&variable.TryGetProperty("name",out var name)&&variable.TryGetProperty("value",out var value))webEnvironment[name.GetString()!]=value.GetString()!;
                        }
                    }
                }
            }
            var webBytes=await Read("web.config",true);
            if(webBytes is not null)
            {
                using var stream=new MemoryStream(webBytes);var web=XDocument.Load(stream);
                foreach(var node in web.Descendants().Where(x=>x.Name.LocalName=="environmentVariable"))
                    if(node.Attribute("name") is { } name&&node.Attribute("value") is { } value)webEnvironment[name.Value]=value.Value;
            }
            string? EffectiveSetting(params string[] names){foreach(var name in names){if(webEnvironment.TryGetValue(name,out var value))return value;if(webEnvironment.TryGetValue("APPSETTING_"+name,out value))return value;}return Setting(names);}
            var environment=EffectiveSetting("ASPNETCORE_ENVIRONMENT","DOTNET_ENVIRONMENT")??"Production";
            if(!System.Text.RegularExpressions.Regex.IsMatch(environment,"^[a-zA-Z0-9_-]+$"))throw new InvalidOperationException("ENVIRONMENT_NAME_NOT_SUPPORTED");
            using var rootConfig=JsonDocument.Parse((await Read("appsettings.json"))!);
            var overlay=await Read("appsettings."+environment+".json",true);
            using var environmentConfig=overlay is null?null:JsonDocument.Parse(overlay);
            string? Config(string section,string key)
            {
                var direct=EffectiveSetting(section+"__"+key,section+":"+key);if(direct is not null)return direct;
                foreach(var document in new[]{environmentConfig,rootConfig})
                    if(document is not null)foreach(var s in document.RootElement.EnumerateObject())
                        if(s.Name.Equals(section,StringComparison.OrdinalIgnoreCase)&&s.Value.ValueKind==JsonValueKind.Object)
                            foreach(var entry in s.Value.EnumerateObject())if(entry.Name.Equals(key,StringComparison.OrdinalIgnoreCase))
                                return entry.Value.ValueKind==JsonValueKind.String?entry.Value.GetString():entry.Value.ValueKind is JsonValueKind.True or JsonValueKind.False?entry.Value.GetBoolean().ToString():null;
                return null;
            }
            var authConnection=Config("ConnectionStrings","DefaultConnection");
            authConnection=EffectiveSetting("SQLAZURECONNSTR_DefaultConnection","SQLCONNSTR_DefaultConnection","CUSTOMCONNSTR_DefaultConnection")??authConnection;
            if(connectionSettings.RootElement.GetProperty("properties").TryGetProperty("connectionStrings",out var connections))
                foreach(var item in connections.EnumerateArray())if(string.Equals(item.GetProperty("name").GetString(),"DefaultConnection",StringComparison.OrdinalIgnoreCase))authConnection=item.GetProperty("connectionString").GetString();
            var sql=new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(authConnection);
            Console.WriteLine(JsonSerializer.Serialize(new{RemoteAuthServer=sql.DataSource,RemoteAuthDatabase=sql.InitialCatalog,Environment=environment,ConnectionSettingResolved=!string.IsNullOrWhiteSpace(authConnection),mode="connection-metadata-only no-credentials"}));
            if(string.Equals(Config("KioskDeviceNotifications","Enabled"),"true",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("WORKER_ALREADY_ENABLED_REQUIRES_REVIEW");
            var firebaseJson=Config("Firebase","ServiceAccountJson")??Setting("FIREBASE_SERVICE_ACCOUNT_JSON");
            if(string.IsNullOrWhiteSpace(firebaseJson))firebaseJson=null;
            var firebaseFile=string.IsNullOrWhiteSpace(firebaseJson)?await Read("firebase-service-account.json",true):null;
            if(firebaseJson?.StartsWith("@Microsoft.KeyVault(",StringComparison.Ordinal)==true)
                Console.WriteLine("SPEC012_FCM_KEYVAULT_REFERENCE_CONFIGURED worker-disabled no-send resolution-checked-separately");
            else if(!string.IsNullOrWhiteSpace(firebaseJson)||firebaseFile is not null)
            {
                using var f=JsonDocument.Parse(firebaseJson??System.Text.Encoding.UTF8.GetString(firebaseFile!));
                var project=f.RootElement.TryGetProperty("project_id",out var id)?id.GetString():null;
                Console.WriteLine("SPEC012_FCM_PROJECT="+(project is not null&&System.Text.RegularExpressions.Regex.IsMatch(project,"^[a-z0-9-]+$")?project:"UNRESOLVED")+" worker-disabled no-send");
            }
            else Console.WriteLine("SPEC012_FCM_PROJECT_UNRESOLVED worker-disabled no-send");
            if(!string.Equals(sql.DataSource.Replace("tcp:","",StringComparison.OrdinalIgnoreCase).Split(',')[0].Trim(),"sql-mantarraya.database.windows.net",StringComparison.OrdinalIgnoreCase)||sql.InitialCatalog!="MarVirtualDb")
            {
                Console.WriteLine(JsonSerializer.Serialize(new{ConfigSections=rootConfig.RootElement.EnumerateObject().Select(x=>x.Name).ToArray(),RuntimeVariableCount=webEnvironment.Count,ARMConnectionSettingNames=properties.EnumerateObject().Where(x=>x.Name.Contains("Connection",StringComparison.OrdinalIgnoreCase)||x.Name.Contains("Environment",StringComparison.OrdinalIgnoreCase)).Select(x=>x.Name).ToArray(),mode="names-only no-values-or-secrets"}));
                throw new InvalidOperationException("REMOTE_AUTH_SQL_TARGET_NOT_APPROVED");
            }
            var maintenance=await Read("app_offline.htm",true);
            if(recoverOwnMaintenance)
            {
                if(maintenance is null){Console.WriteLine("SPEC012_NO_MAINTENANCE_FILE_PRESENT");return 0;}
                if(System.Text.Encoding.UTF8.GetString(maintenance)!="Actualización de API TEST en curso.")throw new InvalidOperationException("MAINTENANCE_FILE_NOT_OWNED");
                using var remove=new HttpRequestMessage(HttpMethod.Delete,"/api/vfs/site/wwwroot/app_offline.htm");remove.Headers.TryAddWithoutValidation("If-Match","*");
                using var result=await kudu.SendAsync(remove,ct);result.EnsureSuccessStatusCode();Console.WriteLine("SPEC012_OWN_MAINTENANCE_RECOVERED no-other-files-changed");return 0;
            }
            if(maintenance is not null)throw new InvalidOperationException("EXISTING_MAINTENANCE_FILE_DO_NOT_REPLACE");
            foreach(var file in new[]{"Mantarraya.Auth.Api.dll","Mantarraya.Auth.Api.pdb"})
            {
                if(!File.Exists(localRoot+file))throw new InvalidOperationException("RELEASE_ARTIFACT_MISSING");
                var previous=await Read(file,true);if(previous is not null)backup.Add(file,previous);
            }
            var backupPath="API/Mantarraya.Auth.Api/bin/spec012-remote-backup/"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");Directory.CreateDirectory(backupPath);
            foreach(var item in backup)await File.WriteAllBytesAsync(Path.Combine(backupPath,item.Key),item.Value,ct);
            async Task Put(string name,byte[] bytes,CancellationToken cancellation)
            {
                for(var attempt=0;attempt<4;attempt++)
                {
                    using var request=new HttpRequestMessage(HttpMethod.Put,"/api/vfs/site/wwwroot/"+name){Content=new ByteArrayContent(bytes)};request.Headers.TryAddWithoutValidation("If-Match","*");
                    using var response=await kudu.SendAsync(request,cancellation);
                    if(response.IsSuccessStatusCode)return;
                    if(response.StatusCode==System.Net.HttpStatusCode.Conflict&&name!="app_offline.htm"&&attempt<3){await Task.Delay(3000,cancellation);continue;}
                    throw new InvalidOperationException("SCM_WRITE_HTTP_"+(int)response.StatusCode+" FILE="+name);
                }
            }
            offline=true;await Put("app_offline.htm",System.Text.Encoding.UTF8.GetBytes("Actualización de API TEST en curso."),ct);
            await Task.Delay(12000,ct);
            foreach(var file in new[]{"Mantarraya.Auth.Api.dll","Mantarraya.Auth.Api.pdb"}){written.Add(file);await Put(file,await File.ReadAllBytesAsync(localRoot+file,ct),ct);}
            using(var remove=new HttpRequestMessage(HttpMethod.Delete,"/api/vfs/site/wwwroot/app_offline.htm"))
            {
                remove.Headers.TryAddWithoutValidation("If-Match","*");using var removed=await kudu.SendAsync(remove,ct);removed.EnsureSuccessStatusCode();
            }
            offline=false;
            Console.WriteLine("SPEC012_API_TEST_BINARY_UPDATED files=2 configuration-preserved worker-disabled no-secret-files no-roles no-push");
            return 0;
        }
        catch(Exception ex)
        {
            Console.WriteLine("SPEC012_DEPLOYMENT_BLOCKED TYPE="+ex.GetType().Name+(ex is InvalidOperationException?" REASON="+ex.Message:ex is HttpRequestException http?" HTTP="+http.StatusCode:""));
            // Antes de provisionar rol, restaurar únicamente binarios propios si la sustitución quedó parcial.
            if(kudu is not null&&offline)
            {
                try
                {
                    foreach(var file in written)
                        if(backup.TryGetValue(file,out var bytes))
                        {
                            using var restore=new HttpRequestMessage(HttpMethod.Put,"/api/vfs/site/wwwroot/"+file){Content=new ByteArrayContent(bytes)};restore.Headers.TryAddWithoutValidation("If-Match","*");
                            using var result=await kudu.SendAsync(restore);result.EnsureSuccessStatusCode();
                        }
                    using var remove=new HttpRequestMessage(HttpMethod.Delete,"/api/vfs/site/wwwroot/app_offline.htm");remove.Headers.TryAddWithoutValidation("If-Match","*");
                    using var removed=await kudu.SendAsync(remove);if(removed.StatusCode!=System.Net.HttpStatusCode.NotFound)removed.EnsureSuccessStatusCode();
                    Console.WriteLine("SPEC012_OWN_BINARY_ROLLBACK_COMPLETED configuration-not-changed");
                }
                catch(Exception rollback){Console.WriteLine("SPEC012_ROLLBACK_REQUIRES_ATTENTION TYPE="+rollback.GetType().Name);}
            }
            return 2;
        }
        finally{kudu?.Dispose();}
    }

    // AUTH-012-012: solo añade una conexión, sin cambiar entorno, credenciales ni otros ajustes.
    internal static async Task<int> ConfigureAuthAsync(string configurationPath,bool fcm=false)
    {
        if(await RunAsync()!=0)return 2;
        try
        {
            string connection;
            if(fcm)connection="@Microsoft.KeyVault(VaultName=kv-mantarraya;SecretName=firebase-service-account-json)";
            else
            {
                using var approved=Spec012SqlValidation.Connection(configurationPath); // solo metadata, sin abrir SQL.
                using var local=JsonDocument.Parse(File.ReadAllText(configurationPath));
                connection=local.RootElement.GetProperty("ConnectionStrings").GetProperty("DefaultConnection").GetString()!;
            }
            var options=new DefaultAzureCredentialOptions{ExcludeInteractiveBrowserCredential=true,ExcludeManagedIdentityCredential=true};if(_tenant!="")options.AdditionallyAllowedTenants.Add(_tenant);
            using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(45));var ct=budget.Token;
            var token=await new DefaultAzureCredential(options).GetTokenAsync(new TokenRequestContext(["https://management.azure.com/.default"],tenantId:_tenant==""?null:_tenant),ct);
            using var client=new HttpClient{BaseAddress=new("https://management.azure.com"),Timeout=TimeSpan.FromSeconds(25)};client.DefaultRequestHeaders.Authorization=new("Bearer",token.Token);
            async Task<(Dictionary<string,string?> Values,string? Etag)> Read()
            {
                using var response=await client.PostAsync(_resource+"/config/appsettings/list?api-version=2022-03-01",new StringContent("{}",System.Text.Encoding.UTF8,"application/json"),ct);
                response.EnsureSuccessStatusCode();using var document=JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
                return(document.RootElement.GetProperty("properties").EnumerateObject().ToDictionary(x=>x.Name,x=>x.Value.ValueKind==JsonValueKind.Null?null:x.Value.GetString(),StringComparer.Ordinal),response.Headers.ETag?.ToString());
            }
            var before=await Read();var key=fcm?"Firebase__ServiceAccountJson":"ConnectionStrings__DefaultConnection";
            if(before.Values.Any(x=>x.Key.Replace("__",":").Equals("KioskDeviceNotifications:Enabled",StringComparison.OrdinalIgnoreCase)&&string.Equals(x.Value,"true",StringComparison.OrdinalIgnoreCase)))throw new InvalidOperationException("WORKER_ENABLED_STOP");
            var existing=before.Values.Keys.FirstOrDefault(x=>x.Replace("__",":").Equals(key.Replace("__",":"),StringComparison.OrdinalIgnoreCase));
            if(existing is not null)
            {
                if(before.Values[existing]==connection){Console.WriteLine(fcm?"SPEC012_FCM_REFERENCE_ALREADY_MATCHES no-change":"SPEC012_AUTH_CONNECTION_ALREADY_MATCHES no-change");return 0;}
                throw new InvalidOperationException("EXISTING_CONNECTION_SETTING_DO_NOT_REPLACE");
            }
            var recheck=await Read();
            if(before.Values.Count!=recheck.Values.Count||before.Values.Any(x=>!recheck.Values.TryGetValue(x.Key,out var value)||value!=x.Value))throw new InvalidOperationException("CONCURRENT_SETTINGS_CHANGE");
            var updated=new Dictionary<string,string?>(before.Values,StringComparer.Ordinal){[key]=connection};
            using var put=new HttpRequestMessage(HttpMethod.Put,_resource+"/config/appsettings?api-version=2022-03-01"){
                Content=new StringContent(JsonSerializer.Serialize(new{properties=updated}),System.Text.Encoding.UTF8,"application/json")};
            if(recheck.Etag is not null)put.Headers.TryAddWithoutValidation("If-Match",recheck.Etag);
            using var result=await client.SendAsync(put,ct);result.EnsureSuccessStatusCode();
            var after=await Read();
            if(!after.Values.TryGetValue(key,out var effective)||effective!=connection||before.Values.Any(x=>!after.Values.TryGetValue(x.Key,out var value)||value!=x.Value)||after.Values.Count!=before.Values.Count+1)
                throw new InvalidOperationException("SETTINGS_POSTCHECK_REQUIRES_ATTENTION");
            Console.WriteLine(fcm?"SPEC012_FCM_REFERENCE_ADDED target=API_TEST vault=kv-mantarraya project=marvirtual-tprefacciones other-settings-preserved worker-disabled no-send":"SPEC012_AUTH_CONNECTION_ADDED target=API_TEST server=sql-mantarraya.database.windows.net database=MarVirtualDb other-settings-preserved environment-unchanged worker-disabled no-secrets-output");return 0;
        }
        catch(Exception ex){Console.WriteLine("SPEC012_AUTH_CONFIGURATION_FAILED TYPE="+ex.GetType().Name+(ex is InvalidOperationException?" REASON="+ex.Message:""));return 2;}
    }

    // AUTH-012-013: frontera de transporte exclusiva de esta herramienta; jamás entrega.
    private sealed class ValidateOnlyFcmHandler : DelegatingHandler
    {
        internal int Validations;
        internal ValidateOnlyFcmHandler():base(new HttpClientHandler{AllowAutoRedirect=false}) { }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            var uri=request.RequestUri?.AbsoluteUri;
            if(uri=="https://fcm.googleapis.com/v1/projects/marvirtual-tprefacciones/messages:send")
            {
                using var json=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                var message=json.RootElement.GetProperty("message").EnumerateObject().Where(x=>x.Name!="token").ToDictionary(x=>x.Name,x=>(object)x.Value.Clone());
                if(message.ContainsKey("topic")||message.ContainsKey("condition"))throw new InvalidOperationException("UNEXPECTED_TARGET");
                message["topic"]="turnno-spec012-validation";
                request.Content=new StringContent(JsonSerializer.Serialize(new{validate_only=true,message}),System.Text.Encoding.UTF8,"application/json");
                Validations++;
            }
            else if(uri!="https://oauth2.googleapis.com/token")throw new InvalidOperationException("UNAPPROVED_FCM_ENDPOINT");
            return await base.SendAsync(request,ct);
        }
    }

    internal static async Task<int> ValidateFcmAsync()
    {
        if(await RunAsync()!=0)return 2;
        try
        {
            using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(55));var ct=budget.Token;
            var options=new DefaultAzureCredentialOptions{ExcludeInteractiveBrowserCredential=true,ExcludeManagedIdentityCredential=true};if(_tenant!="")options.AdditionallyAllowedTenants.Add(_tenant);
            var credential=new DefaultAzureCredential(options);
            var token=await credential.GetTokenAsync(new TokenRequestContext(["https://management.azure.com/.default"],tenantId:_tenant==""?null:_tenant),ct);
            using var arm=new HttpClient{BaseAddress=new("https://management.azure.com"),Timeout=TimeSpan.FromSeconds(20)};arm.DefaultRequestHeaders.Authorization=new("Bearer",token.Token);
            using var response=await arm.GetAsync(_resource+"/config/configreferences/appsettings?api-version=2024-11-01",ct);response.EnsureSuccessStatusCode();
            using var references=JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            string status="NotReported";
            if(references.RootElement.TryGetProperty("properties",out var properties)&&properties.TryGetProperty("Firebase__ServiceAccountJson",out var item)&&item.TryGetProperty("status",out var s))status=s.GetString()??status;
            if(references.RootElement.TryGetProperty("value",out var list))foreach(var entry in list.EnumerateArray())
                if(entry.GetProperty("id").GetString()!.EndsWith("/Firebase__ServiceAccountJson",StringComparison.OrdinalIgnoreCase)&&entry.GetProperty("properties").TryGetProperty("status",out var state))status=state.GetString()??status;
            Console.WriteLine("SPEC012_FCM_API_TEST_KEYVAULT_STATUS="+(System.Text.RegularExpressions.Regex.IsMatch(status,"^[A-Za-z]+$")?status:"Unknown"));
            var vault=new Azure.Security.KeyVault.Secrets.SecretClient(new("https://kv-mantarraya.vault.azure.net/"),credential);
            var secret=await vault.GetSecretAsync("firebase-service-account-json",cancellationToken:ct);
            using(var account=JsonDocument.Parse(secret.Value.Value))
                if(account.RootElement.GetProperty("project_id").GetString()!="marvirtual-tprefacciones"||account.RootElement.GetProperty("token_uri").GetString()!="https://oauth2.googleapis.com/token")throw new InvalidOperationException("FCM_TARGET_NOT_APPROVED");
            var configuration=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["Firebase:ServiceAccountJson"]=secret.Value.Value}).Build();
            using var handler=new ValidateOnlyFcmHandler();using var client=new HttpClient(handler){Timeout=TimeSpan.FromSeconds(20)};
            var service=new Mantarraya.Auth.Api.Services.FirebasePushNotificationService(client,configuration);
            var result=await service.SendToUserDevicesAsync(["synthetic-not-a-device-token"],"Solicitud de autorización de kiosko de prueba",ct,new(Guid.NewGuid(),Guid.NewGuid(),"NEW"));
            var accepted=result.SuccessCount==1&&handler.Validations==1;
            Console.WriteLine("SPEC012_FCM_VALIDATE_ONLY accepted="+accepted+" project=marvirtual-tprefacciones delivery=false device-tokens=0 worker-disabled transport=reused-local-service");
            return accepted&&status=="Resolved"?0:2;
        }
        catch(Exception ex){Console.WriteLine("SPEC012_FCM_VALIDATION_FAILED TYPE="+ex.GetType().Name+" no-secret-token-response-output no-delivery");return 2;}
    }

    internal static async Task<int> InspectFcmAsync()
    {
        if(await RunAsync()!=0)return 2;
        try
        {
            var options=new DefaultAzureCredentialOptions{ExcludeInteractiveBrowserCredential=true,ExcludeManagedIdentityCredential=true};if(_tenant!="")options.AdditionallyAllowedTenants.Add(_tenant);
            var vault=new Azure.Security.KeyVault.Secrets.SecretClient(new("https://kv-mantarraya.vault.azure.net/"),new DefaultAzureCredential(options));
            using var budget=new CancellationTokenSource(TimeSpan.FromSeconds(30));var found=0;var inspected=0;
            await foreach(var property in vault.GetPropertiesOfSecretsAsync(budget.Token))
            {
                if(++inspected>200)break;
                if(!property.Name.Contains("firebase",StringComparison.OrdinalIgnoreCase)&&!property.Name.Contains("fcm",StringComparison.OrdinalIgnoreCase))continue;
                found++;var usable=false;string? project=null;
                if(property.Enabled!=false)
                {
                    var secret=await vault.GetSecretAsync(property.Name,cancellationToken:budget.Token);
                    try
                    {
                        using var json=JsonDocument.Parse(secret.Value.Value);
                        if(json.RootElement.TryGetProperty("project_id",out var id)&&id.ValueKind==JsonValueKind.String&&
                           json.RootElement.TryGetProperty("private_key",out _)&&json.RootElement.TryGetProperty("client_email",out _)&&json.RootElement.TryGetProperty("token_uri",out _))
                        {project=id.GetString();usable=project is not null&&System.Text.RegularExpressions.Regex.IsMatch(project,"^[a-z0-9-]+$");}
                    }
                    catch(JsonException){ }
                }
                Console.WriteLine(JsonSerializer.Serialize(new{FcmSecretName=property.Name,UsableServiceAccount=usable,ProjectId=usable?project:null,mode="read-only metadata no-private-key-token-output no-send"}));
            }
            Console.WriteLine("SPEC012_FCM_VAULT_REVIEW_MATCHES="+found+" worker-disabled no-settings-changed");return 0;
        }
        catch(Azure.RequestFailedException ex){Console.WriteLine("SPEC012_FCM_VAULT_REVIEW_BLOCKED HTTP="+ex.Status+" no-secret-output");return 2;}
        catch(Exception ex){Console.WriteLine("SPEC012_FCM_VAULT_REVIEW_BLOCKED TYPE="+ex.GetType().Name+" no-secret-output");return 2;}
    }
}
