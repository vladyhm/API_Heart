using Azure;
using Azure.Search.Documents;
using Azure.Search.Documents.Models;
using Azure.Search.Documents.Indexes;
using Azure.Search.Documents.Indexes.Models;
using Mantarraya.Auth.Api.Models;

namespace Mantarraya.Auth.Api.Services
{
    public class AzureSearchService
    {
        private readonly SearchClient _searchClient;
        private readonly SearchIndexClient _indexClient;
        private readonly string _indexName;

        public AzureSearchService(IConfiguration config)
        {
            var endpoint = config["Search:Endpoint"];
            var indexName = config["Search:IndexName"];
            var apiKey = config["Search:ApiKey"];

            if (string.IsNullOrWhiteSpace(endpoint) ||
                string.IsNullOrWhiteSpace(indexName) ||
                string.IsNullOrWhiteSpace(apiKey))
            {
                throw new InvalidOperationException("Missing Search configuration values.");
            }

            _searchClient = new SearchClient(new Uri(endpoint), indexName, new AzureKeyCredential(apiKey));
            _indexClient = new SearchIndexClient(new Uri(endpoint), new AzureKeyCredential(apiKey));
            _indexName = indexName;
        }

        public async Task<(bool updated, string message)> EnsureAccentFoldingAnalyzerAsync(string analyzerName = "es_no_accents")
        {
            var index = await _indexClient.GetIndexAsync(_indexName);
            var updated = false;

            var hasAnalyzer = index.Value.Analyzers.Any(a => a.Name.Equals(analyzerName, StringComparison.OrdinalIgnoreCase));
            if (!hasAnalyzer)
            {
                var analyzer = new CustomAnalyzer(analyzerName, LexicalTokenizerName.Standard)
                {
                    TokenFilters =
                    {
                        TokenFilterName.Lowercase,
                        TokenFilterName.AsciiFolding
                    }
                };

                index.Value.Analyzers.Add(analyzer);
                updated = true;
            }

            foreach (var field in index.Value.Fields.OfType<SearchField>())
            {
                if (field.Type != SearchFieldDataType.String || field.IsSearchable != true)
                {
                    continue;
                }

                var targetAnalyzer = new LexicalAnalyzerName(analyzerName);
                if (field.AnalyzerName == null || !field.AnalyzerName.Equals(targetAnalyzer))
                {
                    field.AnalyzerName = targetAnalyzer;
                    field.SearchAnalyzerName = null;
                    field.IndexAnalyzerName = null;
                    updated = true;
                }
            }

            if (!updated)
            {
                return (false, "Index already has analyzer and searchable fields configured.");
            }

            await _indexClient.CreateOrUpdateIndexAsync(index.Value, allowIndexDowntime: true);
            return (true, "Analyzer added and assigned to searchable fields.");
        }

        public async Task<(bool recreated, string message)> RecreateIndexWithAccentAnalyzerAsync(string analyzerName = "es_no_accents")
        {
            try
            {
                await _indexClient.DeleteIndexAsync(_indexName);
            }
            catch (RequestFailedException ex) when (ex.Status == 404)
            {
                // Index did not exist.
            }

            var analyzer = new CustomAnalyzer(analyzerName, LexicalTokenizerName.Standard)
            {
                TokenFilters =
                {
                    TokenFilterName.Lowercase,
                    TokenFilterName.AsciiFolding
                }
            };

            var fields = new List<SearchField>
            {
                new("id", SearchFieldDataType.String)
                {
                    IsKey = true,
                    IsSearchable = true,
                    IsFilterable = true,
                    IsSortable = true
                },
                new("partId", SearchFieldDataType.Int32)
                {
                    IsFilterable = false,
                    IsSortable = false,
                    IsFacetable = false
                },
                new("partNumber", SearchFieldDataType.String)
                {
                    IsSearchable = false,
                    IsFilterable = false,
                    IsSortable = false,
                    IsFacetable = false
                },
                new("name", SearchFieldDataType.String)
                {
                    IsSearchable = false,
                    IsFilterable = false,
                    IsSortable = false,
                    IsFacetable = false
                },
                new("categoryName", SearchFieldDataType.String)
                {
                    IsSearchable = false,
                    IsFilterable = false,
                    IsSortable = false,
                    IsFacetable = false
                },
                new("brandName", SearchFieldDataType.String)
                {
                    IsSearchable = false,
                    IsFilterable = false,
                    IsSortable = false,
                    IsFacetable = false
                },
                new("manufacturerName", SearchFieldDataType.String)
                {
                    IsSearchable = false,
                    IsFilterable = false,
                    IsSortable = false,
                    IsFacetable = false
                },
                new("shortDescription", SearchFieldDataType.String)
                {
                    IsSearchable = false,
                    IsFilterable = false,
                    IsSortable = false,
                    IsFacetable = false
                },
                new("content", SearchFieldDataType.String)
                {
                    IsSearchable = true,
                    IsFilterable = false,
                    IsSortable = false,
                    IsFacetable = false,
                    AnalyzerName = new LexicalAnalyzerName(analyzerName)
                },
                new("price", SearchFieldDataType.Double)
                {
                    IsFilterable = false,
                    IsSortable = false,
                    IsFacetable = false
                },
                new("discountPercentage", SearchFieldDataType.Double)
                {
                    IsFilterable = false,
                    IsSortable = false,
                    IsFacetable = false
                },
                new("discountedPrice", SearchFieldDataType.Double)
                {
                    IsFilterable = false,
                    IsSortable = false,
                    IsFacetable = false
                },
                new("realDiscount", SearchFieldDataType.Double)
                {
                    IsFilterable = false,
                    IsSortable = false,
                    IsFacetable = false
                },
                new("hasDiscount", SearchFieldDataType.Boolean)
                {
                    IsFilterable = false,
                    IsSortable = false,
                    IsFacetable = false
                },
                new("smallImagePaths", SearchFieldDataType.Collection(SearchFieldDataType.String))
                {
                    IsSearchable = false,
                    IsFilterable = false,
                    IsFacetable = false
                },
                new("largeImagePaths", SearchFieldDataType.Collection(SearchFieldDataType.String))
                {
                    IsSearchable = false,
                    IsFilterable = false,
                    IsFacetable = false
                },
                new("isActive", SearchFieldDataType.String)
                {
                    IsSearchable = false,
                    IsFilterable = false,
                    IsSortable = false,
                    IsFacetable = false
                },
                new("lastUpdated", SearchFieldDataType.String)
                {
                    IsSearchable = false,
                    IsFilterable = false,
                    IsSortable = false,
                    IsFacetable = false
                }
            };

            var index = new SearchIndex(_indexName)
            {
                Analyzers = { analyzer },
                Fields = fields
            };

            await _indexClient.CreateIndexAsync(index);
            return (true, "Index recreated with accent-folding analyzer.");
        }

        public async Task<(int indexed, int failed)> IndexDocumentsAsync(IEnumerable<SearchPartDocument> documents)
        {
            var sourceDocs = documents?.ToList() ?? new List<SearchPartDocument>();
            if (sourceDocs.Count == 0)
            {
                return (0, 0);
            }

            var docList = sourceDocs
                .Where(d => !string.IsNullOrWhiteSpace(d.Id))
                .Select(d =>
                {
                    d.Id = d.Id.Trim();
                    return d;
                })
                .ToList();

            if (docList.Count == 0)
            {
                return (0, sourceDocs.Count);
            }

            var succeeded = 0;
            var failed = sourceDocs.Count - docList.Count;

            foreach (var documentsBatch in docList.Chunk(1000))
            {
                var batch = IndexDocumentsBatch.Upload(documentsBatch);
                var response = await _searchClient.IndexDocumentsAsync(batch);
                var batchSucceeded = response.Value.Results.Count(r => r.Succeeded);

                succeeded += batchSucceeded;
                failed += response.Value.Results.Count - batchSucceeded;
            }

            return (succeeded, failed);
        }

        public async Task<IReadOnlyList<SearchPartDocument>> SearchAsync(string query, int top)
        {
            var options = new SearchOptions
            {
                Size = top,
                SearchMode = SearchMode.All,
                QueryType = SearchQueryType.Simple
            };

            // Limit to the fields you marked as searchable in the index.
            options.SearchFields.Add("id");
            options.SearchFields.Add("content");
            var response = await _searchClient.SearchAsync<SearchPartDocument>(query, options);

            var results = new List<SearchPartDocument>();
            await foreach (var result in response.Value.GetResultsAsync())
            {
                results.Add(result.Document);
            }

            return results;
        }
    }
}
