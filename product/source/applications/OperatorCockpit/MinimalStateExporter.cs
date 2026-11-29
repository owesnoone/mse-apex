using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace OperatorCockpit
{
    internal static class MinimalStateExporter
    {
        private static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer { MaxJsonLength = 41943040 };
        private static Thread _workerThread;
        private static string _apexRoot;
        private static string _fbUrl;
        private static string _fbToken;
        private static Dictionary<string, object> _serviceAccountDict;
        private static string _accessToken;
        private static DateTime _tokenExpiryTime = DateTime.MinValue;

        public static void Start(string apexRoot)
        {
            _apexRoot = apexRoot;

            // Load secrets if available
            LoadSecrets();

            _workerThread = new Thread(ExportLoop);
            _workerThread.IsBackground = true;
            _workerThread.Start();
        }

        private static void LoadSecrets()
        {
            try
            {
                string telemetryDir = Path.Combine(_apexRoot, "secrets", "telemetry");
                if (!Directory.Exists(telemetryDir))
                {
                    return;
                }

                // Check for telemetry_config.json
                string configPath = Path.Combine(telemetryDir, "telemetry_config.json");
                if (File.Exists(configPath))
                {
                    string text = SafeReadText(configPath);
                    var dict = Serializer.Deserialize<Dictionary<string, object>>(text);
                    if (dict != null)
                    {
                        if (dict.ContainsKey("firebase_url"))
                        {
                            _fbUrl = dict["firebase_url"] as string;
                            if (!string.IsNullOrEmpty(_fbUrl))
                            {
                                _fbUrl = _fbUrl.Trim();
                                if (!_fbUrl.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                                {
                                    _fbUrl = string.Concat(_fbUrl.TrimEnd('/'), "/state.json");
                                }
                            }
                        }
                        if (dict.ContainsKey("firebase_token"))
                        {
                            _fbToken = (dict["firebase_token"] as string).Trim();
                        }
                    }
                }

                // Also scan for service account JSON files
                string[] files = Directory.GetFiles(telemetryDir, "*.json");
                foreach (string file in files)
                {
                    if (Path.GetFileName(file).Equals("telemetry_config.json", StringComparison.OrdinalIgnoreCase))
                        continue;

                    try
                    {
                        string text = SafeReadText(file);
                        var dict = Serializer.Deserialize<Dictionary<string, object>>(text);
                        if (dict != null && dict.ContainsKey("type") && "service_account".Equals(dict["type"] as string, StringComparison.OrdinalIgnoreCase))
                        {
                            _serviceAccountDict = dict;
                            if (string.IsNullOrEmpty(_fbUrl) && dict.ContainsKey("project_id"))
                            {
                                _fbUrl = string.Format("https://{0}-default-rtdb.firebaseio.com/state.json", dict["project_id"]);
                            }
                            break;
                        }
                    }
                    catch { }
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("FAILED_TO_LOAD_TELEMETRY_SECRETS: " + ex.Message);
            }
        }

        private static string ResolveActiveMode(string secretsRoot)
        {
            try
            {
                string path1 = Path.Combine(secretsRoot, "routing", "routing.profiles.json");
                string path2 = Path.Combine(secretsRoot, "routing", "profiles.json");

                string targetPath = null;
                if (File.Exists(path1))
                {
                    targetPath = path1;
                }
                else if (File.Exists(path2))
                {
                    targetPath = path2;
                }

                if (targetPath != null)
                {
                    string content = SafeReadText(targetPath);
                    if (!string.IsNullOrEmpty(content))
                    {
                        Match match = Regex.Match(content, "\"executionMode\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase);
                        if (match.Success)
                        {
                            string val = match.Groups[1].Value.Trim().ToLowerInvariant();
                            if (!string.IsNullOrEmpty(val))
                            {
                                return val;
                            }
                        }
                    }
                }
            }
            catch
            {
                // Fallback to default
            }

            return "testnet";
        }

        private static void ExportLoop()
        {
            while (true)
            {
                try
                {
                    ExportMinimalState();
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine("EXPORT_ERROR: " + ex.Message);
                }
                Thread.Sleep(5000); // 5 seconds
            }
        }

        private static void ExportMinimalState()
        {
            string secretsRoot = Path.Combine(_apexRoot, "secrets");
            string activeMode = ResolveActiveMode(secretsRoot);
            string liveRoot = Path.Combine(_apexRoot, "runtime", "live", activeMode);

            // Read source files
            Dictionary<string, object> system = ReadJsonFile(Path.Combine(liveRoot, "SYSTEM_STATE.json"));
            Dictionary<string, object> session = ReadJsonFile(Path.Combine(liveRoot, "execution_session_state.json"));
            Dictionary<string, object> next = ReadJsonFile(Path.Combine(liveRoot, "next_action.json"));
            Dictionary<string, object> incidents = ReadJsonFile(Path.Combine(liveRoot, "SYSTEM_INCIDENTS.json"));
            Dictionary<string, object> pnl = ReadJsonFile(Path.Combine(liveRoot, "pnl_truth.json"));

            if (system == null || session == null)
                return;

            string mainnetState = GetString(system, "mainnet_state");
            if (string.IsNullOrEmpty(mainnetState))
                mainnetState = GetString(system, "mainnet");

            string lawfulState = GetString(system, "current_lawful_state");
            if (string.IsNullOrEmpty(lawfulState))
                lawfulState = GetString(system, "lawful_state");

            string blocker = GetString(system, "exact_blocker");
            if (string.IsNullOrEmpty(blocker))
                blocker = GetString(system, "current_exact_blocker");
            if (string.IsNullOrEmpty(blocker))
                blocker = GetString(system, "current_blocker");
            if (string.IsNullOrEmpty(blocker))
                blocker = GetString(session, "ExactBlocker");

            string nextAction = GetString(system, "current_next_action");
            if (string.IsNullOrEmpty(nextAction))
                nextAction = GetString(next, "next_action");
            if (string.IsNullOrEmpty(nextAction))
                nextAction = GetString(next, "action");

            string systemStatus = "RUNNING";
            if (string.Equals(lawfulState, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(mainnetState, "LOCKED_NO_PROOF", StringComparison.OrdinalIgnoreCase))
            {
                systemStatus = "WARNING";
            }
            if (!string.IsNullOrEmpty(blocker) && !string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                systemStatus = "WARNING";
            }

            var incidentsList = incidents != null && incidents.ContainsKey("incidents") ? incidents["incidents"] as IList : null;
            if (incidentsList != null && incidentsList.Count > 0)
            {
                systemStatus = "INCIDENT";
            }

            string statusText = "APEX-LIVE " + systemStatus;
            string systemMode = "TESTNET MAKER-ONLY";
            if (string.Equals(mainnetState, "armed", StringComparison.OrdinalIgnoreCase))
            {
                systemMode = "MAINNET LIVE";
            }

            double dailyPnlUsdt = 0;
            if (pnl != null && pnl.ContainsKey("DayPnl"))
            {
                dailyPnlUsdt = ParseDoubleSafe(pnl["DayPnl"]);
            }

            double balance = 1000;
            if (session != null)
            {
                if (session.ContainsKey("AvailableBalanceUsdt"))
                    balance = ParseDoubleSafe(session["AvailableBalanceUsdt"]);
                else if (session.ContainsKey("TestnetBudgetUsdt"))
                    balance = ParseDoubleSafe(session["TestnetBudgetUsdt"]);
            }

            double dailyPnlPct = 0;
            if (balance > 0)
            {
                dailyPnlPct = (dailyPnlUsdt / balance) * 100.0;
            }

            // Slots extraction
            var slots = new List<Dictionary<string, object>>();
            slots.Add(ParseSlot(session, 1, liveRoot));

            Dictionary<string, object> secondary = ReadJsonFile(Path.Combine(liveRoot, "execution_session_state.secondary.json"));
            slots.Add(ParseSlot(secondary, 2, liveRoot));

            slots.Add(new Dictionary<string, object>
            {
                { "index", 3 },
                { "state", "EMPTY" },
                { "symbol", "" },
                { "side", "" },
                { "size_usdt", 0.0 },
                { "margin_usdt", 0.0 },
                { "pnl_pct", 0.0 },
                { "leverage", 0 },
                { "queue_seniority", null }
            });

            string nextActionText = "Next Action: " + (string.IsNullOrEmpty(nextAction) ? "None" : nextAction);
            if (!string.IsNullOrEmpty(blocker) && !string.Equals(blocker, "NONE", StringComparison.OrdinalIgnoreCase))
            {
                nextActionText = "Blocker: " + blocker;
            }

            var minimalState = new Dictionary<string, object>
            {
                { "system_status", systemStatus },
                { "status_text", statusText },
                { "system_mode", systemMode },
                { "daily_pnl_pct", dailyPnlPct },
                { "daily_pnl_usdt", dailyPnlUsdt },
                { "next_action", nextActionText },
                { "slots", slots }
            };

            string json = Serializer.Serialize(minimalState);

            // Save locally
            string outputPath = Path.Combine(liveRoot, "ui_minimal_projection.json");
            File.WriteAllText(outputPath, json);

            // Push to Firebase if configured
            if (!string.IsNullOrEmpty(_fbUrl))
            {
                PushToFirebase(json);
            }
        }

        private static Dictionary<string, object> ParseSlot(Dictionary<string, object> session, int index, string liveRoot)
        {
            var slot = new Dictionary<string, object>();
            slot["index"] = index;
            slot["state"] = "EMPTY";
            slot["symbol"] = "";
            slot["side"] = "";
            slot["size_usdt"] = 0.0;
            slot["margin_usdt"] = 0.0;
            slot["pnl_pct"] = 0.0;
            slot["leverage"] = 0;
            slot["queue_seniority"] = null;

            if (session == null)
                return slot;

            string status = GetString(session, "SessionStatus");
            string symbol = GetString(session, "OwnerSymbol");
            string posSide = GetString(session, "PositionSideTruth");

            bool isActive = string.Equals(status, "ACTIVE", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(status, "RUNNING", StringComparison.OrdinalIgnoreCase);

            bool hasPosition = !string.IsNullOrEmpty(posSide) &&
                               !string.Equals(posSide, "NO_POSITION", StringComparison.OrdinalIgnoreCase) &&
                               !string.Equals(posSide, "NONE", StringComparison.OrdinalIgnoreCase);

            long buyOrderId = ParseLongSafe(session.ContainsKey("BuyOrderId") ? session["BuyOrderId"] : 0);
            long sellOrderId = ParseLongSafe(session.ContainsKey("SellOrderId") ? session["SellOrderId"] : 0);

            if (hasPosition)
            {
                slot["state"] = "POSITION";
                slot["symbol"] = symbol;
                slot["side"] = posSide;

                double amt = 0.0;
                if (session.ContainsKey("ProofOwnerPositionAmt") && session["ProofOwnerPositionAmt"] != null)
                {
                    amt = ParseDoubleSafe(session["ProofOwnerPositionAmt"]);
                }
                if (amt == 0.0 && session.ContainsKey("ExchangePositionAmt") && session["ExchangePositionAmt"] != null)
                {
                    amt = ParseDoubleSafe(session["ExchangePositionAmt"]);
                }
                if (amt == 0.0 && session.ContainsKey("BuyExecutedQty") && session["BuyExecutedQty"] != null)
                {
                    amt = ParseDoubleSafe(session["BuyExecutedQty"]);
                }

                double price = 0.0;
                if (session.ContainsKey("ProofOwnerEntryPrice") && session["ProofOwnerEntryPrice"] != null)
                {
                    price = ParseDoubleSafe(session["ProofOwnerEntryPrice"]);
                }
                if (price == 0.0 && session.ContainsKey("ExchangeEntryPrice") && session["ExchangeEntryPrice"] != null)
                {
                    price = ParseDoubleSafe(session["ExchangeEntryPrice"]);
                }
                if (price == 0.0 && session.ContainsKey("BuyAvgPrice") && session["BuyAvgPrice"] != null)
                {
                    price = ParseDoubleSafe(session["BuyAvgPrice"]);
                }

                int leverage = ParseIntSafe(session.ContainsKey("EntryLeverage") ? session["EntryLeverage"] : 20);
                if (leverage <= 0) leverage = 20;

                double notional = Math.Abs(amt * price);
                double margin = leverage > 0 ? (notional / leverage) : 0.0;

                slot["size_usdt"] = notional;
                slot["margin_usdt"] = margin;
                slot["pnl_pct"] = ParseDoubleSafe(session.ContainsKey("RealizedPnlPct") ? session["RealizedPnlPct"] : 0);
                slot["leverage"] = leverage;
            }
            else if (isActive && (buyOrderId > 0 || sellOrderId > 0))
            {
                slot["state"] = "ORDER";
                slot["symbol"] = symbol;
                slot["side"] = buyOrderId > 0 ? "LONG" : "SHORT";

                string card = GetString(session, "DecisionCardTruth");
                string scan = GetString(session, "CandidateScanTruth");

                // Parse quantity
                double qty = 0.0;
                string qtyStr = ExtractValuePipe(card, "qty");
                if (string.IsNullOrEmpty(qtyStr)) qtyStr = ExtractValuePipe(scan, "qty");
                if (string.IsNullOrEmpty(qtyStr)) qtyStr = ExtractValue(card, "qty");
                if (string.IsNullOrEmpty(qtyStr)) qtyStr = ExtractValue(scan, "qty");
                if (!string.IsNullOrEmpty(qtyStr))
                {
                    qty = ParseDoubleSafe(qtyStr);
                }

                // Fallbacks to executed quantities
                if (qty == 0.0)
                {
                    if (session.ContainsKey("BuyExecutedQty") && session["BuyExecutedQty"] != null)
                    {
                        qty = ParseDoubleSafe(session["BuyExecutedQty"]);
                    }
                    if (qty == 0.0 && session.ContainsKey("SellExecutedQty") && session["SellExecutedQty"] != null)
                    {
                        qty = ParseDoubleSafe(session["SellExecutedQty"]);
                    }
                    if (qty == 0.0 && session.ContainsKey("ProofOwnerPositionAmt") && session["ProofOwnerPositionAmt"] != null)
                    {
                        qty = Math.Abs(ParseDoubleSafe(session["ProofOwnerPositionAmt"]));
                    }
                }

                // Parse price
                double price = 0.0;
                string priceStr = ExtractValuePipe(card, "entry_limit_price");
                if (string.IsNullOrEmpty(priceStr)) priceStr = ExtractValuePipe(card, "entry_reference_price");
                if (string.IsNullOrEmpty(priceStr)) priceStr = ExtractValuePipe(scan, "entry_limit_price");
                if (string.IsNullOrEmpty(priceStr)) priceStr = ExtractValuePipe(scan, "price_reference");
                if (string.IsNullOrEmpty(priceStr)) priceStr = ExtractValue(card, "entry_limit_price");
                if (string.IsNullOrEmpty(priceStr)) priceStr = ExtractValue(scan, "entry_limit_price");
                if (!string.IsNullOrEmpty(priceStr))
                {
                    price = ParseDoubleSafe(priceStr);
                }

                // Fallbacks to executed quantities or book prices
                if (price == 0.0)
                {
                    if (session.ContainsKey("BuyAvgPrice") && session["BuyAvgPrice"] != null)
                    {
                        price = ParseDoubleSafe(session["BuyAvgPrice"]);
                    }
                    if (price == 0.0 && session.ContainsKey("SellAvgPrice") && session["SellAvgPrice"] != null)
                    {
                        price = ParseDoubleSafe(session["SellAvgPrice"]);
                    }
                    if (price == 0.0 && session.ContainsKey("BookBidPrice") && session["BookBidPrice"] != null)
                    {
                        price = ParseDoubleSafe(session["BookBidPrice"]);
                    }
                    if (price == 0.0 && session.ContainsKey("BookAskPrice") && session["BookAskPrice"] != null)
                    {
                        price = ParseDoubleSafe(session["BookAskPrice"]);
                    }
                    if (price == 0.0 && session.ContainsKey("EntryLimitPrice") && session["EntryLimitPrice"] != null)
                    {
                        price = ParseDoubleSafe(session["EntryLimitPrice"]);
                    }
                }

                int leverage = ParseIntSafe(session.ContainsKey("EntryLeverage") ? session["EntryLeverage"] : 20);
                if (leverage <= 0) leverage = 20;

                double notional = qty * price;
                double margin = leverage > 0 ? (notional / leverage) : 0.0;

                slot["size_usdt"] = notional;
                slot["margin_usdt"] = margin;
                slot["pnl_pct"] = 0.0;
                slot["leverage"] = leverage;
                slot["queue_seniority"] = session.ContainsKey("MakerQueueSeniorityPct") ? ParseDoubleSafe(session["MakerQueueSeniorityPct"]) : 0.0;
            }

            return slot;
        }

        private static void PushToFirebase(string json)
        {
            try
            {
                string url = _fbUrl;
                string token = null;

                if (_serviceAccountDict != null)
                {
                    token = GetAccessToken();
                }
                else if (!string.IsNullOrEmpty(_fbToken))
                {
                    token = _fbToken;
                }

                if (!string.IsNullOrEmpty(token))
                {
                    if (_serviceAccountDict != null)
                    {
                        url = string.Concat(url, "?access_token=", token);
                    }
                    else
                    {
                        url = string.Concat(url, "?auth=", token);
                    }
                }

                var request = (HttpWebRequest)WebRequest.Create(url);
                request.Proxy = null;
                request.Method = "PUT";
                request.ContentType = "application/json";
                request.Timeout = 5000;

                byte[] bytes = Encoding.UTF8.GetBytes(json);
                request.ContentLength = bytes.Length;

                using (var stream = request.GetRequestStream())
                {
                    stream.Write(bytes, 0, bytes.Length);
                }

                using (var response = (HttpWebResponse)request.GetResponse())
                {
                    // Success
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("FIREBASE_PUSH_FAILED: " + ex.Message);
            }
        }

        private static string GetAccessToken()
        {
            if (_serviceAccountDict == null)
                return null;

            if (!string.IsNullOrEmpty(_accessToken) && DateTime.UtcNow < _tokenExpiryTime - TimeSpan.FromMinutes(5))
            {
                return _accessToken;
            }

            try
            {
                string clientEmail = _serviceAccountDict["client_email"] as string;
                string privateKeyPem = _serviceAccountDict["private_key"] as string;

                string base64Key = privateKeyPem
                    .Replace("-----BEGIN PRIVATE KEY-----", "")
                    .Replace("-----END PRIVATE KEY-----", "")
                    .Replace("\n", "")
                    .Replace("\r", "")
                    .Trim();

                byte[] keyBytes = Convert.FromBase64String(base64Key);
                using (var rsa = DecodePrivateKeyInfo(keyBytes))
                {
                    if (rsa == null)
                        return null;

                    long iat = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
                    long exp = iat + 3600;

                    var header = new Dictionary<string, object>
                    {
                        { "alg", "RS256" },
                        { "typ", "JWT" }
                    };

                    var claim = new Dictionary<string, object>
                    {
                        { "iss", clientEmail },
                        { "scope", "https://www.googleapis.com/auth/userinfo.email https://www.googleapis.com/auth/firebase.database" },
                        { "aud", "https://oauth2.googleapis.com/token" },
                        { "exp", exp },
                        { "iat", iat }
                    };

                    string headerJson = Serializer.Serialize(header);
                    string claimJson = Serializer.Serialize(claim);

                    string headerB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));
                    string claimB64 = Base64UrlEncode(Encoding.UTF8.GetBytes(claimJson));

                    string input = string.Concat(headerB64, ".", claimB64);
                    byte[] inputBytes = Encoding.UTF8.GetBytes(input);

                    byte[] signatureBytes;
                    using (var sha256 = new SHA256CryptoServiceProvider())
                    {
                        signatureBytes = rsa.SignData(inputBytes, sha256);
                    }

                    string signatureB64 = Base64UrlEncode(signatureBytes);
                    string jwt = string.Concat(input, ".", signatureB64);

                    var request = (HttpWebRequest)WebRequest.Create("https://oauth2.googleapis.com/token");
                    request.Proxy = null;
                    request.Method = "POST";
                    request.ContentType = "application/x-www-form-urlencoded";
                    request.Timeout = 10000;

                    string postData = "grant_type=urn:ietf:params:oauth:grant-type:jwt-bearer&assertion=" + jwt;
                    byte[] postBytes = Encoding.UTF8.GetBytes(postData);
                    request.ContentLength = postBytes.Length;

                    using (var stream = request.GetRequestStream())
                    {
                        stream.Write(postBytes, 0, postBytes.Length);
                    }

                    using (var response = request.GetResponse())
                    using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                    {
                        string responseText = reader.ReadToEnd();
                        var resDict = Serializer.Deserialize<Dictionary<string, object>>(responseText);
                        if (resDict != null && resDict.ContainsKey("access_token"))
                        {
                            _accessToken = resDict["access_token"] as string;
                            int expiresIn = 3600;
                            if (resDict.ContainsKey("expires_in"))
                            {
                                int.TryParse(resDict["expires_in"].ToString(), out expiresIn);
                            }
                            _tokenExpiryTime = DateTime.UtcNow.AddSeconds(expiresIn);
                            return _accessToken;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("FAILED_TO_GET_OAUTH_TOKEN: " + ex.Message);
            }

            return null;
        }

        private static RSACryptoServiceProvider DecodePrivateKeyInfo(byte[] pkcs8)
        {
            using (var ms = new MemoryStream(pkcs8))
            using (var rd = new BinaryReader(ms))
            {
                byte tag = rd.ReadByte();
                if (tag != 0x30) return null;

                int length = ReadLength(rd);

                tag = rd.ReadByte();
                if (tag != 0x02) return null;
                int verLen = ReadLength(rd);
                rd.ReadBytes(verLen);

                tag = rd.ReadByte();
                if (tag != 0x30) return null;
                int algLen = ReadLength(rd);
                rd.ReadBytes(algLen);

                tag = rd.ReadByte();
                if (tag != 0x04) return null;
                int privKeyLen = ReadLength(rd);

                tag = rd.ReadByte();
                if (tag != 0x30) return null;
                int rsaSeqLen = ReadLength(rd);

                tag = rd.ReadByte();
                if (tag != 0x02) return null;
                int rsaVerLen = ReadLength(rd);
                rd.ReadBytes(rsaVerLen);

                byte[] modulus = ReadInteger(rd);
                byte[] publicExponent = ReadInteger(rd);
                byte[] privateExponent = ReadInteger(rd);
                byte[] prime1 = ReadInteger(rd);
                byte[] prime2 = ReadInteger(rd);
                byte[] exponent1 = ReadInteger(rd);
                byte[] exponent2 = ReadInteger(rd);
                byte[] coefficient = ReadInteger(rd);

                int keySize = modulus.Length;
                int halfSize = keySize / 2;

                var rsa = new RSACryptoServiceProvider();
                var rsaParams = new RSAParameters
                {
                    Modulus = modulus,
                    Exponent = publicExponent,
                    D = PadToLength(privateExponent, keySize),
                    P = PadToLength(prime1, halfSize),
                    Q = PadToLength(prime2, halfSize),
                    DP = PadToLength(exponent1, halfSize),
                    DQ = PadToLength(exponent2, halfSize),
                    InverseQ = PadToLength(coefficient, halfSize)
                };
                rsa.ImportParameters(rsaParams);
                return rsa;
            }
        }

        private static byte[] PadToLength(byte[] input, int length)
        {
            if (input == null) return null;
            if (input.Length == length) return input;
            byte[] temp = new byte[length];
            if (input.Length > length)
            {
                Array.Copy(input, input.Length - length, temp, 0, length);
            }
            else
            {
                Array.Copy(input, 0, temp, length - input.Length, input.Length);
            }
            return temp;
        }

        private static int ReadLength(BinaryReader rd)
        {
            byte b = rd.ReadByte();
            if ((b & 0x80) == 0)
            {
                return b;
            }
            int count = b & 0x7F;
            int len = 0;
            for (int i = 0; i < count; i++)
            {
                len = (len << 8) | rd.ReadByte();
            }
            return len;
        }

        private static byte[] ReadInteger(BinaryReader rd)
        {
            byte tag = rd.ReadByte();
            if (tag != 0x02) return null;
            int count = ReadLength(rd);
            byte[] bytes = rd.ReadBytes(count);
            if (bytes[0] == 0x00 && bytes.Length > 1)
            {
                byte[] temp = new byte[bytes.Length - 1];
                Array.Copy(bytes, 1, temp, 0, temp.Length);
                return temp;
            }
            return bytes;
        }

        private static string Base64UrlEncode(byte[] input)
        {
            string base64 = Convert.ToBase64String(input);
            return base64.Split('=')[0].Replace('+', '-').Replace('/', '_');
        }

        private static Dictionary<string, object> ReadJsonFile(string path)
        {
            try
            {
                if (!File.Exists(path))
                    return null;
                string text = SafeReadText(path);
                return Serializer.Deserialize<Dictionary<string, object>>(text);
            }
            catch
            {
                return null;
            }
        }

        private static string SafeReadText(string path)
        {
            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var reader = new StreamReader(fs, System.Text.Encoding.UTF8))
                    {
                        return reader.ReadToEnd();
                    }
                }
                catch (IOException)
                {
                    if (attempt == 7) throw;
                    Thread.Sleep(50);
                }
            }
            return string.Empty;
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            if (dict == null || !dict.ContainsKey(key))
                return string.Empty;
            object val = dict[key];
            return val == null ? string.Empty : val.ToString();
        }

        private static double ParseDoubleSafe(object value)
        {
            if (value == null) return 0;
            double d;
            if (double.TryParse(value.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out d))
                return d;
            return 0;
        }

        private static long ParseLongSafe(object value)
        {
            if (value == null) return 0;
            long l;
            if (long.TryParse(value.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out l))
                return l;
            return 0;
        }

        private static int ParseIntSafe(object value)
        {
            if (value == null) return 0;
            int i;
            if (int.TryParse(value.ToString(), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out i))
                return i;
            return 0;
        }

        private static string ExtractValue(string source, string key)
        {
            if (string.IsNullOrEmpty(source)) return null;
            string target = key + ":";
            int idx = source.IndexOf(target);
            if (idx < 0) return null;
            int start = idx + target.Length;
            int end = source.IndexOf('~', start);
            if (end < 0) end = source.Length;
            return source.Substring(start, end - start);
        }

        private static string ExtractValuePipe(string source, string key)
        {
            if (string.IsNullOrEmpty(source)) return null;
            string target = key + "=";
            int idx = source.IndexOf(target);
            if (idx < 0) return null;
            int start = idx + target.Length;
            int end = source.IndexOf('|', start);
            if (end < 0) end = source.Length;
            return source.Substring(start, end - start);
        }
    }
}
