
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using OllamaSharp;

// ==========================================
// STEP 1: CONNECT TO OLLAMA
// ==========================================

var HttpClient= new HttpClient
{
    BaseAddress = new Uri("https://had-pub-costa-fish.trycloudflare.com/"),
    Timeout = TimeSpan.FromMinutes(5)

};
IChatClient chatClient = new OllamaApiClient(HttpClient, "qwen2.5:7b");

// ==========================================
// STEP 2: SYSTEM PROMPT
// ==========================================

const string systemPrompt = """
    You extract structured information from customer support messages.

    Return JSON only.

    Rules:
    - orderIds: Every order number explicitly mentioned.
      Use [] if no order number is mentioned.
    - category: Exactly one of Damaged, Late, WrongItem,
      Exchange, Refund, Complaint, Other.
    - wantsRefund: True only if the customer explicitly
      asks for their money back.
    - urgency: An integer from 1 to 5.
      1 = Calm question.
      3 = Unhappy customer.
      5 = Angry or time-critical customer.

    Never invent order numbers.
    Never return null for urgency.
    """;

// ==========================================
// STEP 3: TEST MESSAGES
// ==========================================

// AppContext.BaseDirectory is the folder the .exe runs from,
// which is where the file gets copied to.
string path = Path.Combine(AppContext.BaseDirectory, "evalcases.json");
string json = await File.ReadAllTextAsync(path);

// Web defaults match camelCase JSON names ("expectedOrderIds")
// to C# property names ("ExpectedOrderIds").
var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
List<EvalCase> cases = JsonSerializer.Deserialize<List<EvalCase>>(json, options)!;

// ==========================================
// STEP 4: RUN THE EVAL
// ==========================================
int ordersCorrect = 0, refundCorrect = 0, urgencyCorrect = 0, flagged = 0;
var failures = new List<string>();

foreach (var c in cases)
{
    var (result, problems) = await ExtractAsync(c.Message);

    if (result is null)
    {
        flagged++;
        failures.Add($"FLAGGED: {c.Message}");
        continue;
    }

    // TODO 1: compare the order lists. [1048, 1207] and [1207, 1048]
    // must count as equal. result.OrderIds can also be null.
    bool ordersOk = false;

    bool refundOk = result.WantsRefund == c.ExpectedWantsRefund;

    // TODO 2: true if result.Urgency falls between the expected min and max.
    bool urgencyOk = false;

    if (ordersOk) ordersCorrect++;
    if (refundOk) refundCorrect++;
    if (urgencyOk) urgencyCorrect++;

    if (!ordersOk || !refundOk || !urgencyOk)
    {
        failures.Add($"""
            MESSAGE:  {c.Message}
            ORDERS:   expected [{string.Join(", ", c.ExpectedOrderIds)}], got [{string.Join(", ", result.OrderIds ?? [])}]
            REFUND:   expected {c.ExpectedWantsRefund}, got {result.WantsRefund}
            URGENCY:  expected {c.ExpectedUrgencyMin}-{c.ExpectedUrgencyMax}, got {result.Urgency}
            """);
    }
}

Console.WriteLine($"\nOrders:  {ordersCorrect}/{cases.Count}");
Console.WriteLine($"Refund:  {refundCorrect}/{cases.Count}");
Console.WriteLine($"Urgency: {urgencyCorrect}/{cases.Count}");
Console.WriteLine($"Flagged for human review: {flagged}");

Console.WriteLine("\n===== FAILURES =====");
foreach (var f in failures) Console.WriteLine(f + "\n");

// ==========================================
// STEP 5: EXTRACT STRUCTURED INFORMATION
// ==========================================

async Task<(SupportTicketAnalysis? Result, List<string> Problems)>
    ExtractAsync(string message, int maxAttempts = 3)
{
    List<string> lastProblems = [];

    var history = new List<ChatMessage>
    {
        new(ChatRole.System, systemPrompt),
        new(ChatRole.User, message)
    };

    for (int attempt = 1; attempt <= maxAttempts; attempt++)
    {
        ChatResponse<SupportTicketAnalysis>? response = null;

        try
        {
            response = await chatClient.GetResponseAsync<SupportTicketAnalysis>(
                history,
                new ChatOptions
                {
                    Temperature = 0
                }
            );

            SupportTicketAnalysis analysis = response.Result;

            lastProblems = Validate(analysis);

            if (lastProblems.Count == 0)
            {
                return (analysis, lastProblems);
            }

            Console.WriteLine(
                $"Attempt {attempt} failed validation: {string.Join("; ", lastProblems)}"
            );
        }
        catch (JsonException ex)
        {
            lastProblems = [$"Invalid JSON: {ex.Message}"];

            Console.WriteLine($"Attempt {attempt} returned invalid JSON.");
        }

        // Give the model feedback so it can correct its answer.

        history.Add(
            new ChatMessage(
                ChatRole.Assistant,
                response?.Text ?? "(Invalid output)"
            )
        );

        history.Add(
            new ChatMessage(
                ChatRole.User,
                $"Your previous answer was invalid: {string.Join("; ", lastProblems)}. Please return corrected JSON."
            )
        );
    }

    return (null, lastProblems);
}

// ==========================================
// STEP 6: VALIDATE THE AI RESPONSE
// ==========================================

static List<string> Validate(SupportTicketAnalysis analysis)
{
    List<string> problems = [];

    if (analysis.OrderIds is null)
    {
        problems.Add("OrderIds is missing.");
    }
    else if (analysis.OrderIds.Any(id => id <= 0))
    {
        problems.Add("Order IDs must be positive numbers.");
    }

    if (!Enum.IsDefined(analysis.Category))
    {
        problems.Add("Invalid category.");
    }

    if (analysis.WantsRefund is null)
    {
        problems.Add("WantsRefund is missing.");
    }

    if (analysis.Urgency is null or < 1 or > 5)
    {
        problems.Add("Urgency must be an integer between 1 and 5.");
    }

    return problems;
}

// ==========================================
// STEP 7: DEFINE ALLOWED CATEGORIES
// ==========================================

public enum TicketCategory
{
    Damaged,
    Late,
    WrongItem,
    Exchange,
    Refund,
    Complaint,
    Other
}

// ==========================================
// STEP 8: DEFINE STRUCTURED OUTPUT
// ==========================================

public record SupportTicketAnalysis(
    List<int>? OrderIds,

    [property: JsonConverter(typeof(JsonStringEnumConverter))]
    TicketCategory Category,

    bool? WantsRefund,

    int? Urgency
);
public record EvalCase(
    string Message,
    List<int> ExpectedOrderIds,
    bool ExpectedWantsRefund,
    int ExpectedUrgencyMin,
    int ExpectedUrgencyMax);
