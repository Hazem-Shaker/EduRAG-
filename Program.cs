using Microsoft.AspNetCore.Http.Features;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;
using Microsoft.SemanticKernel.Connectors.OpenAI;
using Microsoft.SemanticKernel.Embeddings;
using MongoDB.Driver;
using RAG.Models;
using RAG.Services;

namespace RAG
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // Local secrets file — listed in .gitignore; overrides appsettings.json
            builder.Configuration.AddJsonFile("appsettings.Secrets.json", optional: true, reloadOnChange: true);

            builder.Services.Configure<RagOptions>(builder.Configuration.GetSection(RagOptions.SectionName));

            var ragSection = builder.Configuration.GetSection(RagOptions.SectionName);
            var ragMaxBytes = ragSection.GetValue<long?>("MaxUploadBytes") ?? 52_428_800;
            builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = ragMaxBytes);
            builder.Services.Configure<FormOptions>(o =>
            {
                o.MultipartBodyLengthLimit = ragMaxBytes;
                o.ValueLengthLimit = int.MaxValue;
            });

            builder.Services.Configure<IISServerOptions>(o =>
            {
                o.MaxRequestBodySize = ragMaxBytes;
            });

            builder.Services.AddAntiforgery(o =>
            {
                o.HeaderName = "RequestVerificationToken";
            });

            var mongoConn = builder.Configuration.GetConnectionString("MongoDB");
            if (string.IsNullOrWhiteSpace(mongoConn))
                throw new InvalidOperationException("Connection string 'MongoDB' is missing. Set it via user secrets: ConnectionStrings:MongoDB");

            var mongoDbName = builder.Configuration["MongoDB:DatabaseName"] ?? "RagChat";
            builder.Services.AddSingleton<IMongoClient>(_ => new MongoClient(mongoConn));
            builder.Services.AddSingleton<IMongoDatabase>(sp =>
                sp.GetRequiredService<IMongoClient>().GetDatabase(mongoDbName));

            var apiKey = builder.Configuration["OpenAI:ApiKey"];
            if (string.IsNullOrWhiteSpace(apiKey))
                throw new InvalidOperationException("OpenAI:ApiKey is missing. Set it via user secrets.");

            var chatModel = builder.Configuration["OpenAI:ChatModel"] ?? "gpt-4o-mini";
            var embeddingModel = builder.Configuration["OpenAI:EmbeddingModel"] ?? "text-embedding-3-small";

            builder.Services.AddSingleton<Kernel>(sp =>
            {
                var kb = Kernel.CreateBuilder();
                kb.AddOpenAIChatCompletion(chatModel, apiKey);
                kb.AddOpenAITextEmbeddingGeneration(embeddingModel, apiKey);
                return kb.Build();
            });

            builder.Services.AddSingleton<IChatCompletionService>(sp =>
                sp.GetRequiredService<Kernel>().GetRequiredService<IChatCompletionService>());
            builder.Services.AddSingleton<ITextEmbeddingGenerationService>(sp =>
                sp.GetRequiredService<Kernel>().GetRequiredService<ITextEmbeddingGenerationService>());

            builder.Services.AddSingleton<IFileTextExtractor, FileTextExtractor>();
            builder.Services.AddSingleton<IConversationRepository, ConversationRepository>();
            builder.Services.AddSingleton<IDocumentChunkRepository, DocumentChunkRepository>();
            builder.Services.AddSingleton<IChunkIndexService, ChunkIndexService>();
            builder.Services.AddSingleton<IDocumentIngestionService, DocumentIngestionService>();
            builder.Services.AddSingleton<ISqlSchemaIngestionService, SqlSchemaIngestionService>();
            builder.Services.AddSingleton<IRagChatService, RagChatService>();
            builder.Services.AddHostedService<MongoIndexInitializer>();

            builder.Services.AddControllersWithViews();

            var app = builder.Build();

            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Home/Error");
                app.UseHsts();
            }

            app.UseHttpsRedirection();
            app.UseRouting();

            app.UseAuthorization();

            app.MapStaticAssets();
            // Literal "Index" avoids /Rag/{guid} being parsed as action = guid (which breaks chat after upload).
            app.MapControllerRoute(
                    name: "rag_index",
                    pattern: "Rag/Index/{id?}",
                    defaults: new { controller = "Rag", action = "Index" });
            app.MapControllerRoute(
                    name: "default",
                    pattern: "{controller=Rag}/{action=Index}/{id?}")
                .WithStaticAssets();

            app.Run();
        }
    }
}
