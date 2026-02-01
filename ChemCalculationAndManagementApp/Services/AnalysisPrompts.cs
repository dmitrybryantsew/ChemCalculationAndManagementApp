namespace ChemCalculationAndManagementApp.Services
{
    public static class AnalysisPrompts
    {
        // A dictionary to map the folder name (parameter) to the correct AI prompt.
        private static readonly Dictionary<string, string> Prompts = new()
        {
            // Prompt for Stemma/Desma leg weight images
            ["pu_legs"] = "I need three numbers out of this image: first is station - it's in top left and its integer, second is weight it's in middle right and third is bottom left injection volume. answer in this way(without quotes): \"station, weight, volume\"",
            ["tpu_legs"] = "I need three numbers out of this image: first is station - it's in top left and its integer, second is weight it's in middle right and third is bottom left injection volume. answer in this way(without quotes): \"station, weight, volume\"",

            // Placeholder prompts for other parameter types
            ["ContainersData"] = "Analyze this image of a container or barrel and extract the batch number, production date, and expiration date as a JSON object.",
            ["pu_puParams"] = "From this image, extract the PU/ISO ratio, tank temperatures, and material mass. Provide the data as a JSON object.",
            ["tpu_tpuParams"] = "From this image, extract the temperatures for all five heating zones. Provide the data as a JSON object with keys 'zone1' through 'zone5'."
        };

        public static string GetPromptFor(string parameterType)
        {
            if (Prompts.TryGetValue(parameterType, out var prompt))
            {
                return prompt;
            }

            // Return a default or error prompt if the type is unknown
            return "Please analyze the contents of this image.";
        }
    }
}