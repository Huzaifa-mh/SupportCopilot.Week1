using System.ComponentModel;
using Microsoft.Extensions.AI;
using OllamaSharp;


//Connecting To the local ollama Server:
IChatClient chatClient = new OllamaApiClient(
    new Uri("https://simply-camcorders-successful-lesson.trycloudflare.com/"),  //tunnel URL
    "qwen2.5:7b");

//step 3: inputs
string message = """
    hey so order 1043 came in today and the screen is cracked, not happy at all. can u just send me my money back?
    """;

//step 2:
public record SupportTicketAnalysis(
    [property: Description("Oder number mentioned, e.g. 1043. Null if no order is mentioned.")]
    int? OrderId,

    [property: Description("Pne of: Damaged, Late, WrongItem, Refund, Other")]
    string Category,

    [property: Description("True only if the customer explicitly asks for money back.")]
    bool WantsRefund,

    [property: Description("Urgency from 1 (low) to 5 (high).")]
    int Urgency
    );

//Step 4:
var response = await chatClient.GetResponseAsync<SupportTicketAnalysis>(
    $"Extract the fields from this customer message:\n{message}",
    new ChatOptions { temperature = 0 });

// STEP 5 — Use the typed result.
SupportTicketAnalysis analysis = response.Result;
Console.WriteLine($"Order:    {analysis.OrderId}");
Console.WriteLine($"Category: {analysis.Category}");
Console.WriteLine($"Refund:   {analysis.WantsRefund}");
Console.WriteLine($"Urgency:  {analysis.Urgency}");

