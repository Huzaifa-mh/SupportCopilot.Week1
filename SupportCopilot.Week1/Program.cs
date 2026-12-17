using System.ComponentModel;
using System.Text.Json;
using Microsoft.Extensions.AI;
using OllamaSharp;

// STEP 1: Connect to Ollama (keep your tunnel URL here).
IChatClient chatClient = new OllamaApiClient(
    new Uri("https://posing-legitimate-outdoor-earth.trycloudflare.com/"),
    "qwen2.5:7b");


// STEP 3: The allowed values, checked in code (the model can ignore the description).
string[] allowedCategories = ["Damaged", "Late", "WrongItem", "Refund", "Complaint", "Other"];

// STEP 4: Ask the model, parse, and validate. Retry on bad output.
async Task<(SupportTicketAnalysis? Result, List<string> Problems)> ExtractAsync(string message, int maxAttempts = 3)
{
    List<string> lastProblems = new();

    for (int attempt = 1; attempt <= maxAttempts; attempt++)
    {
        try
        {
            var response = await chatClient.GetResponseAsync<SupportTicketAnalysis>(
                $"Extract the fields from this customer message:\n{message}",
                new ChatOptions { Temperature = 0 });

            SupportTicketAnalysis analysis = response.Result;
            lastProblems = Validate(analysis, allowedCategories);

            if (lastProblems.Count == 0)
                return (analysis, lastProblems);

            Console.WriteLine($"  Attempt {attempt} failed validation: {string.Join("; ", lastProblems)}");
        }
        catch (JsonException ex)
        {
            lastProblems = [$"Invalid JSON from model: {ex.Message}"];
            Console.WriteLine($"  Attempt {attempt} returned invalid JSON.");
        }
    }

    return (null, lastProblems); // Flag for a human after the last attempt.
}

// STEP 5: Check the values in code.
static List<string> Validate(SupportTicketAnalysis a, string[] allowedCategories)
{
    var problems = new List<string>();

    if (a.Urgency is null or < 1 or > 5)
        problems.Add($"Urgency must be 1 to 5, got {a.Urgency?.ToString() ?? "null"}");

    if (a.Category is null || !allowedCategories.Contains(a.Category))
        problems.Add($"Unknown category '{a.Category}'");

    if (a.WantsRefund is null)
        problems.Add("WantsRefund is missing");

    return problems;
}

// STEP 6: Run the five test messages.
string[] messages =
[
    "hey so order 1043 came in today and the screen is cracked, not happy at all. can u just send me my money back?",
    "hey so the screen is cracked, not happy at all. can u just send me my money back?",
    "this is ridiculous, where is my package",
    "Hey, so I have ordered a package whose order number is 1048 and 1207, both the parcel received is damaged and I want a refund for both of them. Please help me out with this issue as soon as possible.",
    "Hi, I ordered something last week. The box came fine but the item inside is the wrong size. I'd like to exchange it, and my order is the one I placed on the 3rd, which I think is order 1051. I'm not asking for money back, just a different size. Thanks."
];

for (int i = 0; i < messages.Length; i++)
{
    Console.WriteLine($"\n=== Test {i + 1} ===");
    var (result, problems) = await ExtractAsync(messages[i]);

    if (result is null)
    {
        Console.WriteLine($"  FLAGGED FOR HUMAN REVIEW: {string.Join("; ", problems)}");
        continue;
    }

    Console.WriteLine($"  Orders:   {(result.OrderIds is null ? "none" : string.Join(", ", result.OrderIds))}");
    Console.WriteLine($"  Category: {result.Category}");
    Console.WriteLine($"  Refund:   {result.WantsRefund}");
    Console.WriteLine($"  Urgency:  {result.Urgency}");
}

// STEP 2: Describe the output. Fields are nullable so a missing value
// doesn't crash the parser. We check them ourselves afterwards.
public record SupportTicketAnalysis(
    [property: Description("All order numbers mentioned, e.g. [1043, 1207]. Empty list if none.")]
    List<int>? OrderIds,

    [property: Description("Exactly one of: Damaged, Late, WrongItem, Refund, Complaint, Other")]
    string? Category,

    [property: Description("True only if the customer explicitly asks for money back.")]
    bool? WantsRefund,

    [property: Description("Urgency as a whole number from 1 (low) to 5 (high). Never 0.")]
    int? Urgency);