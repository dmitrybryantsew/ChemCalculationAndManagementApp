namespace ChemCalculationAndManagementApp.Services
{
    public static class AnalysisPrompts
    {
        public static string GetPromptFor(string machineName, string parameterType)
        {
            // Normalize inputs
            machineName = machineName?.Replace(" ", "") ?? ""; // e.g., "Desma3"

            // --- DESMA 3 SPECIFIC PROMPTS ---
            if (machineName.Contains("Desma3", StringComparison.OrdinalIgnoreCase))
            {
                if (parameterType.Contains("pu_legs"))
                {
                    return @"You are analyzing a screen from a Desma machine showing PU injection weights.
1. Look for the row containing Station numbers (1, 2, 3, 4, 5, 6...).
2. Look for the row labeled 'A1' or 'Colorless' containing values typically > 100 (e.g., 175.0, 145.0).
3. Extract the Station Number and the corresponding PU Weight.
4. Output strictly as a JSON array of objects. Do not add markdown formatting.
Format: [{ ""station"": 1, ""pu_val"": 175.0 }, { ""station"": 2, ""pu_val"": 175.0 }]";
                }

                if (parameterType.Contains("tpu_legs"))
                {
                    return @"You are analyzing a screen from a Desma machine showing TPU injection weights.
1. Look for the row containing Station numbers (1, 2, 3, 4, 5, 6...).
2. Look for the row containing values between 20 and 100 (e.g., 49, 50, 34). This represents the TPU weight.
3. Extract the Station Number and the corresponding TPU Weight.
4. Output strictly as a JSON array of objects. Do not add markdown formatting.
Format: [{ ""station"": 1, ""tpu_val"": 50 }, { ""station"": 2, ""tpu_val"": 49 }]";
                }

                if (parameterType.Contains("pu_puParams"))
                {
                    return @"Analyze this PU Setting screen. It is either a Ratio screen or a Temperature screen.
1. If it shows 'Ratio' or 'Mixing': Extract the ratio value (e.g., 100:85).
2. If it shows 'Temperature' (A1 or B1): Extract the 'Desired' (left) and 'Actual' (right) temperatures.
3. Output strictly as JSON.
Format if Ratio: { ""type"": ""ratio"", ""value"": ""100:85"" }
Format if Temp: { ""type"": ""temp"", ""component"": ""A1"", ""set"": 40, ""act"": 44.8 }";
                }

                if (parameterType.Contains("tpu_tpuParams"))
                {
                    return @"Analyze the TPU Temperature table.
1. Identify the Zones (Zone 1, Zone 2, Zone 3, Zone 4, Nozzle/Die).
2. For each zone, extract the Left value (Set Temp) and Right value (Actual Temp).
3. Output strictly as JSON.
Format: { ""zone1"": {""set"": 160, ""act"": 154}, ""zone2"": {""set"": 170, ""act"": 166} }";
                }
            }

            // --- DEFAULT PROMPTS (for other machines or fallback) ---
            // Legacy prompts for backward compatibility
            if (parameterType.Contains("pu_legs") || parameterType.Contains("tpu_legs"))
            {
                return @"I need three numbers out of this image: first is station - it's in top left and its integer, second is weight it's in middle right and third is bottom left injection volume. answer in this way(without quotes): ""station, weight, volume""";
            }

            if (parameterType.Contains("ContainersData"))
            {
                return "Analyze this image of a container or barrel and extract the batch number, production date, and expiration date as a JSON object.";
            }

            if (parameterType.Contains("pu_puParams"))
            {
                return "From this image, extract the PU/ISO ratio, tank temperatures, and material mass. Provide the data as a JSON object.";
            }

            if (parameterType.Contains("tpu_tpuParams"))
            {
                return "From this image, extract the temperatures for all five heating zones. Provide the data as a JSON object with keys 'zone1' through 'zone5'.";
            }

            // Fallback prompt
            return "Analyze this image and extract all visible data tables as JSON.";
        }
    }
}