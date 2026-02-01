using Google.Apis.Auth.OAuth2;
using Google.Apis.Services;
using Google.Apis.Sheets.v4;
using Google.Apis.Sheets.v4.Data;
using Google.Apis.Util.Store; // Needed for Windows FileDataStore
using Newtonsoft.Json;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace ChemCalculationAndManagementApp.Services
{
    public class GoogleSheetsService
    {
        // --- Configuration ---
        // Android/iOS IDs (Keep your existing ones here)
        private const string IOS_CLIENT_ID = "YOUR_IOS_CLIENT_ID.apps.googleusercontent.com";
        private const string ANDROID_CLIENT_ID = "GOOGLE_OAUTH_CLIENT_ID_REMOVED";

        // --- WINDOWS CONFIGURATION (PASTE YOUR NEW KEYS HERE) ---
        private const string WINDOWS_CLIENT_ID = "GOOGLE_OAUTH_CLIENT_ID_REMOVED";
        private const string WINDOWS_CLIENT_SECRET = "GOOGLE_OAUTH_CLIENT_SECRET_REMOVED";

        // Mobile Config
        private const string REDIRECT_URI = "com.googleusercontent.apps.288715676910-bqh348p288k1oiq2ki4956iv6pdug70v:/oauth2redirect";
        private const string GOOGLE_AUTH_URL = "https://accounts.google.com/o/oauth2/v2/auth";
        private const string GOOGLE_TOKEN_URL = "https://oauth2.googleapis.com/token";
        private const string SHEETS_SCOPE = "https://www.googleapis.com/auth/spreadsheets";
        private const string REFRESH_TOKEN_KEY = "google_refresh_token";

        private SheetsService _sheetsService;

        public async Task<bool> AuthenticateAsync()
        {
            try
            {
                // BRANCH LOGIC: WINDOWS vs MOBILE
                if (DeviceInfo.Platform == DevicePlatform.WinUI)
                {
                    return await AuthenticateWindowsAsync();
                }
                else
                {
                    return await AuthenticateMobileAsync();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"CRITICAL AUTHENTICATION ERROR: {ex}");
                throw; // Rethrow to show in the UI Log
            }
        }

        // --- WINDOWS AUTHENTICATION LOGIC ---
        private async Task<bool> AuthenticateWindowsAsync()
        {
            try
            {
                Debug.WriteLine("Starting Windows Authentication...");

                // 1. Define the secrets
                var secrets = new ClientSecrets
                {
                    ClientId = WINDOWS_CLIENT_ID,
                    ClientSecret = WINDOWS_CLIENT_SECRET
                };

                // 2. Use the official Google Library to handle the browser interaction
                // This automatically handles the redirect to localhost
                var credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
                    secrets,
                    new[] { SheetsService.Scope.Spreadsheets },
                    "user",
                    CancellationToken.None,
                    new FileDataStore("Google.Auth.Store") // Stores tokens in %AppData%
                );

                // 3. Initialize the service
                _sheetsService = new SheetsService(new BaseClientService.Initializer()
                {
                    HttpClientInitializer = credential,
                    ApplicationName = "ChemCalculationAndManagementApp"
                });

                Debug.WriteLine("Windows Authentication Successful.");
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Windows Auth Failed: {ex.Message}");
                // If the user closes the browser window, this exception triggers
                return false;
            }
        }

        // --- MOBILE AUTHENTICATION LOGIC (Your existing code) ---
        private async Task<bool> AuthenticateMobileAsync()
        {
            // 1. Try to use a stored refresh token first
            var refreshToken = await SecureStorage.Default.GetAsync(REFRESH_TOKEN_KEY);
            if (!string.IsNullOrEmpty(refreshToken))
            {
                Debug.WriteLine("Found existing refresh token. Attempting to refresh.");
                if (await RefreshAccessTokenAsync(refreshToken))
                {
                    Debug.WriteLine("Token refresh successful.");
                    return true;
                }
                Debug.WriteLine("Refresh token failed. Proceeding with full authentication.");
            }

            // 2. If no valid refresh token, start the full PKCE auth flow
            return await PerformFullAuthenticationMobileAsync();
        }

        private async Task<bool> PerformFullAuthenticationMobileAsync()
        {
            // --- PKCE Flow Step 1: Create Code Verifier and Challenge ---
            var codeVerifier = GenerateCodeVerifier();
            var codeChallenge = GenerateCodeChallenge(codeVerifier);
            string clientId = GetClientIdForMobile();

            // --- PKCE Flow Step 2: Build the Authorization URL ---
            var authUrl = new Uri(
                $"{GOOGLE_AUTH_URL}?" +
                $"client_id={clientId}&" +
                $"redirect_uri={REDIRECT_URI}&" +
                "response_type=code&" +
                "scope=" + SHEETS_SCOPE + "&" +
                "code_challenge=" + codeChallenge + "&" +
                "code_challenge_method=S256&" +
                "access_type=offline");

            // --- PKCE Flow Step 3: Launch WebAuthenticator ---
            var authResult = await WebAuthenticator.Default.AuthenticateAsync(authUrl, new Uri(REDIRECT_URI));
            var authorizationCode = authResult?.Properties["code"];

            if (string.IsNullOrEmpty(authorizationCode))
            {
                Debug.WriteLine("Authentication failed or was cancelled.");
                return false;
            }

            // --- PKCE Flow Step 4: Exchange Authorization Code for Tokens ---
            return await ExchangeCodeForTokensAsync(authorizationCode, codeVerifier);
        }

        private async Task<bool> ExchangeCodeForTokensAsync(string code, string codeVerifier, bool isRefresh = false)
        {
            string clientId = GetClientIdForMobile();
            var tokenRequestBody = new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["redirect_uri"] = REDIRECT_URI
            };

            if (isRefresh)
            {
                tokenRequestBody["grant_type"] = "refresh_token";
                tokenRequestBody["refresh_token"] = code;
            }
            else
            {
                tokenRequestBody["grant_type"] = "authorization_code";
                tokenRequestBody["code"] = code;
                tokenRequestBody["code_verifier"] = codeVerifier;
            }

            using var httpClient = new HttpClient();
            using var request = new HttpRequestMessage(HttpMethod.Post, GOOGLE_TOKEN_URL)
            {
                Content = new FormUrlEncodedContent(tokenRequestBody)
            };

            var response = await httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var errorContent = await response.Content.ReadAsStringAsync();
                Debug.WriteLine($"Error exchanging code for token: {errorContent}");
                return false;
            }

            var responseContent = await response.Content.ReadAsStringAsync();
            var tokenResponse = JsonConvert.DeserializeObject<TokenResponse>(responseContent);

            if (!string.IsNullOrEmpty(tokenResponse.RefreshToken))
            {
                await SecureStorage.Default.SetAsync(REFRESH_TOKEN_KEY, tokenResponse.RefreshToken);
            }

            var credential = GoogleCredential.FromAccessToken(tokenResponse.AccessToken);
            _sheetsService = new SheetsService(new BaseClientService.Initializer()
            {
                HttpClientInitializer = credential,
                ApplicationName = "ChemCalculationAndManagementApp"
            });

            return true;
        }

        private async Task<bool> RefreshAccessTokenAsync(string refreshToken)
        {
            return await ExchangeCodeForTokensAsync(refreshToken, null, isRefresh: true);
        }

        public async Task<bool> AppendDataAsync(string spreadsheetId, string range, IList<IList<object>> data)
        {
            if (_sheetsService == null)
            {
                Debug.WriteLine("Service not authenticated. Please authenticate first.");
                if (!await AuthenticateAsync()) return false;
            }

            var valueRange = new ValueRange { Values = data };
            var appendRequest = _sheetsService.Spreadsheets.Values.Append(valueRange, spreadsheetId, range);
            appendRequest.ValueInputOption = SpreadsheetsResource.ValuesResource.AppendRequest.ValueInputOptionEnum.USERENTERED;

            await appendRequest.ExecuteAsync();
            return true;
        }

        // --- Helper Methods ---
        private string GetClientIdForMobile() =>
            DeviceInfo.Platform == DevicePlatform.iOS ? IOS_CLIENT_ID : ANDROID_CLIENT_ID;

        private string GenerateCodeVerifier()
        {
            const string chars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ1234567890-._~";
            var random = new RNGCryptoServiceProvider();
            var bytes = new byte[128];
            random.GetBytes(bytes);
            var sb = new StringBuilder(128);
            foreach (var b in bytes)
            {
                sb.Append(chars[b % chars.Length]);
            }
            return sb.ToString();
        }

        private string GenerateCodeChallenge(string codeVerifier)
        {
            using var sha256 = SHA256.Create();
            var challengeBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(codeVerifier));
            return Base64UrlEncode(challengeBytes);
        }

        private string Base64UrlEncode(byte[] bytes)
        {
            return Convert.ToBase64String(bytes)
                .Replace('+', '-')
                .Replace('/', '_')
                .TrimEnd('=');
        }
    }

    public class TokenResponse
    {
        [JsonProperty("access_token")]
        public string AccessToken { get; set; }

        [JsonProperty("refresh_token")]
        public string RefreshToken { get; set; }
    }
}