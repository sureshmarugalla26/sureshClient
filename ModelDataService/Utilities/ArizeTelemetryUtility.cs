
using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Core.DTOs.Chat;
using ALG.AI.Agentic.Core.DTOs.Models.Resort.HotelImages;
using ALG.AI.Agentic.Core.DTOs.Packages;
using Newtonsoft.Json;
using System.Diagnostics;
using System.Text.Json;
using DiagnosticActivity = System.Diagnostics.Activity;

namespace ModelDataService.Utilities
{
    public static class ArizeTelemetryUtility
    {
        #region Chatservice

        public static void SetChatRequestTelemetry(DiagnosticActivity? activity, ChatRequest request)
        {
            activity?.SetTag(Constants.SPANKIND, Constants.CHAIN);
            activity?.SetTag(Constants.SESSIONID, request.SessionId ?? string.Empty);
            activity?.SetTag(Constants.USERID, request.AnonymousId ?? string.Empty);
            activity?.SetTag(Constants.INPUTVALUE, request.Message ?? string.Empty);
            activity?.SetTag(Constants.INPUTMIMETYPE, Constants.TEXTPLAIN);
            activity?.SetTag(Constants.QUERY, request.Message ?? string.Empty);
            activity?.SetTag(Constants.REQUESTORIGIN, request.Origin ?? string.Empty);
            activity?.SetTag(Constants.REQUESTSOURCE, request.RequestSource ?? string.Empty);
            activity?.SetTag(Constants.CHATSUGGESTIONCODE, request.SuggestionCd ?? string.Empty);
            activity?.SetTag(Constants.CONVERSATIONTURNTYPE, string.IsNullOrWhiteSpace(request.SuggestionCd) ? Constants.FREETEXTTURNTYPE : Constants.GUIDEDFLOWTURNTYPE);
        }

        public static void SetPiiTelemetry(DiagnosticActivity? activity, string? input, bool piiDetected)
        {
            activity?.SetTag(Constants.SPANKIND, Constants.TOOL);
            activity?.SetTag(Constants.TOOLNAME, Constants.AZUREPIIDETECTIONTOOL);
            activity?.SetTag(Constants.TOOLTYPE, Constants.PIIDETECTORTOOLTYPE);
            activity?.SetTag(Constants.INPUTVALUE, input ?? string.Empty);
            activity?.SetTag(Constants.INPUTMIMETYPE, Constants.TEXTPLAIN);
            activity?.SetTag(Constants.OUTPUTVALUE, piiDetected ? Constants.PIIDETECTEDMESSAGE : Constants.NOPIIMESSAGE);
            activity?.SetTag(Constants.OUTPUTMIMETYPE, Constants.TEXTPLAIN);
            activity?.SetTag(Constants.PIIDETECTED, piiDetected);
        }

        public static void SetChatSuccessTelemetry(DiagnosticActivity? activity, string? response)
        {
            activity?.SetTag(Constants.OUTPUTVALUE, response ?? string.Empty);
            activity?.SetTag(Constants.OUTPUTMIMETYPE, Constants.TEXTPLAIN);
            activity?.SetTag(Constants.RESPONSE, response ?? string.Empty);
            activity?.SetTag(Constants.TRACESTATUS, Constants.SUCCESS);
            activity?.SetStatus(ActivityStatusCode.Ok);
        }

        public static void SetLlmRequestTelemetry(DiagnosticActivity? activity, string? input)
        {
            activity?.SetTag(Constants.SPANKIND, Constants.LLM);
            activity?.SetTag(Constants.LLMPROVIDER, Constants.AZUREOPENAI);
            activity?.SetTag(Constants.LLMSYSTEM, Constants.OPENAI);
            activity?.SetTag(Constants.LLMMODELNAME, Constants.GPT4O);
            activity?.SetTag(Constants.LLMDEPLOYMENTNAME, Constants.GPT4O);
            activity?.SetTag(Constants.LLMREQUESTTYPE, Constants.CHATCOMPLETION);
            activity?.SetTag(Constants.LLMOPERATION, Constants.CHATOPERATION);
            activity?.SetTag(Constants.LLMPROMPTTEMPLATE, Constants.TRAVELPACKAGEEXTRACTORPROMPT);
            activity?.SetTag(Constants.LLMREQUESTTEMPERATURE, 0.7);
            activity?.SetTag(Constants.INPUTVALUE, input ?? string.Empty);
            activity?.SetTag(Constants.INPUTMIMETYPE, Constants.TEXTPLAIN);
        }
        public static void SetLlmResponseTelemetry(DiagnosticActivity? activity, string? assistantReply, int promptTokenCount = 0, int completionTokenCount = 0)
        {
            activity?.SetTag(Constants.OUTPUTVALUE, assistantReply ?? string.Empty);
            activity?.SetTag(Constants.OUTPUTMIMETYPE, Constants.TEXTPLAIN);
            activity?.SetTag(Constants.LLMTOKENPROMPT, promptTokenCount);
            activity?.SetTag(Constants.LLMTOKENCOMPLETION, completionTokenCount);
            activity?.SetTag(Constants.LLMTOKENTOTAL, promptTokenCount + completionTokenCount);
            activity?.SetStatus(ActivityStatusCode.Ok);
        }

        public static void SetLlMChatCompletionActivity(DiagnosticActivity? activity, CommonResponse completionResponse)
        {
            var assistantReply = GetAssistantReply(completionResponse.Data);
            activity?.SetTag(Constants.OUTPUTVALUE, assistantReply);
            activity?.SetTag(Constants.RESPONSE, assistantReply);
            activity?.SetTag(Constants.OUTPUTMIMETYPE, Constants.TEXTPLAIN);
            activity?.SetStatus(ActivityStatusCode.Ok);
        }
        public static void SetRetrieverRequestTelemetry(DiagnosticActivity? activity, ChatInputs chatInputs)
        {
            activity?.SetTag(Constants.SPANKIND, Constants.RETRIEVER);
            activity?.SetTag(Constants.RETRIEVERNAME, Constants.PACKAGERETRIEVER);
            activity?.SetTag(Constants.RETRIEVERTYPE, Constants.TRAVELPACKAGESEARCH);
            activity?.SetTag(Constants.RETRIEVALDESTINATION, chatInputs.Destination ?? string.Empty);
            activity?.SetTag(Constants.RETRIEVALORIGIN, chatInputs.Origin ?? string.Empty);
            activity?.SetTag(Constants.RETRIEVALLISTTYPE, chatInputs.ListType ?? string.Empty);
            activity?.SetTag(Constants.INPUTVALUE, JsonConvert.SerializeObject(new
            {
                destination = chatInputs.Destination,
                origin = chatInputs.Origin,
                nights = chatInputs.Nights,
                listType = chatInputs.ListType
            }));
            activity?.SetTag(Constants.INPUTMIMETYPE, Constants.APPLICATIONJSON);
        }

        public static void SetRetrieverResponseTelemetry(DiagnosticActivity? activity, ICollection<Package>? packages, long latencyMs)
        {
            activity?.SetTag(Constants.RETRIEVALLATENCYMS, latencyMs);
            activity?.SetTag(Constants.RETRIEVEDDOCUMENTS, JsonConvert.SerializeObject(packages?.Select(p => new
            {
                hotel_name = p.HotelName,
                destination_name = p.DestinationName,
                package_price = p.PackagePrice,
                departure_date = p.DepartureDate,
                hotel_rating = p.HotelRating,
                destination_code = p.DestinationCode,
                nights = p.Nights,
                origin_name = p.OriginName,
                origin_code = p.OriginCode
            })));
            activity?.SetTag(Constants.OUTPUTMIMETYPE, Constants.APPLICATIONJSON);
            int retrievedPackageCount = packages?.Count ?? 0;
            activity?.SetTag(Constants.RETRIEVALCOUNT, retrievedPackageCount);
            activity?.SetTag(Constants.RETRIEVALSUCCESS, retrievedPackageCount > 0);
            activity?.SetStatus(ActivityStatusCode.Ok);
        }
        public static void SetSummaryRequestTelemetry(DiagnosticActivity? activity, string? input)
        {
            activity?.SetTag(Constants.SPANKIND, Constants.LLM);
            activity?.SetTag(Constants.LLMPROVIDER, Constants.AZUREOPENAI);
            activity?.SetTag(Constants.LLMSYSTEM, Constants.OPENAI);
            activity?.SetTag(Constants.LLMMODELNAME, Constants.GPT4O);
            activity?.SetTag(Constants.LLMOPERATION, Constants.SUMMARIZATION);
            activity?.SetTag(Constants.LLMREQUESTTYPE, Constants.SUMMARIZATION);
            activity?.SetTag(Constants.INPUTVALUE, input ?? string.Empty);
            activity?.SetTag(Constants.INPUTMIMETYPE, Constants.TEXTPLAIN);
        }
        public static void SetSummaryResponseTelemetry(DiagnosticActivity? activity, string? response)
        {
            activity?.SetTag(Constants.OUTPUTVALUE, response ?? string.Empty);
            activity?.SetTag(Constants.OUTPUTMIMETYPE, Constants.TEXTPLAIN);
            activity?.SetStatus(ActivityStatusCode.Ok);
        }
        public static void SetChatResponseTelemetry(DiagnosticActivity? activity, string? assistantReply,
            int packageCount,
            bool isPackages,
            bool isFlow,
            bool isFunctionCall,
            long latencyMs)
        {
            activity?.SetTag(Constants.PACKAGECOUNT, packageCount);
            activity?.SetTag(Constants.HASPACKAGES, packageCount > 0);
            activity?.SetTag(Constants.FUNCTIONCALL, isFunctionCall);
            activity?.SetTag(Constants.ISFLOW, isFlow);

            activity?.SetTag(Constants.RESPONSETYPE,
                isPackages
                    ? Constants.PACKAGESRESPONSETYPE
                    : Constants.TEXTRESPONSETYPE);

            activity?.SetTag(
                Constants.OUTPUTVALUE,
                assistantReply ?? string.Empty);

            activity?.SetTag(
                Constants.RESPONSE,
                assistantReply ?? string.Empty);

            activity?.SetTag(Constants.OUTPUTMIMETYPE, Constants.TEXTPLAIN);
            activity?.SetTag(Constants.TRACESTATUS, Constants.SUCCESS);

            activity?.SetTag(
                Constants.RESPONSELENGTH,
                assistantReply?.Length ?? 0);

            activity?.SetTag(Constants.LATENCYMS, latencyMs);
            activity?.SetStatus(ActivityStatusCode.Ok);
        }

        public static void SetErrorTelemetry(DiagnosticActivity? activity, Exception ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            activity?.SetTag(Constants.TRACESTATUS, Constants.FAILED);
            activity?.SetTag(Constants.ERRORTYPE, ex.GetType().Name);
            activity?.SetTag(Constants.ERRORMESSAGE, ex.Message);
        }

        #endregion chatservice

        #region Hotelchatservice

        public static void SetChatRequestTelemetry(DiagnosticActivity? activity, HotelChatRequest request)
        {
            activity?.SetTag(Constants.SPANKIND, Constants.CHAIN);
            activity?.SetTag(Constants.SESSIONID, request.SessionId ?? string.Empty);
            activity?.SetTag(Constants.INPUTVALUE, request.Message ?? string.Empty);
            activity?.SetTag(Constants.INPUTMIMETYPE, Constants.TEXTPLAIN);
            activity?.SetTag(Constants.QUERY, request.Message ?? string.Empty);
            activity?.SetTag(Constants.REQUESTORIGIN, request.Origin ?? string.Empty);
            activity?.SetTag(Constants.REQUESTSOURCE, "Resort");
            activity?.SetTag(Constants.HOTELCODE, request.HotelCode ?? string.Empty);
            activity?.SetTag(Constants.HOTELNAME, request.HotelName ?? string.Empty);
            activity?.SetTag(Constants.HOTELBRAND, request.Brand ?? string.Empty);
        }

        // DTO-independent hotel LLM response telemetry.
        public static void SetHotelLlmResponseTelemetry(
            DiagnosticActivity? activity,
            string? assistantReply,
            int promptTokenCount = 0,
            int completionTokenCount = 0)
        {
            activity?.SetTag(
                Constants.OUTPUTVALUE,
                assistantReply ?? string.Empty);

            activity?.SetTag(Constants.OUTPUTMIMETYPE, Constants.TEXTPLAIN);
            activity?.SetTag(Constants.LLMTOKENPROMPT, promptTokenCount);
            activity?.SetTag(Constants.LLMTOKENCOMPLETION, completionTokenCount);

            activity?.SetTag(
                Constants.LLMTOKENTOTAL,
                promptTokenCount + completionTokenCount);

            activity?.SetStatus(ActivityStatusCode.Ok);
        }

        private static string GetAssistantReply(object? data)
        {
            if (data == null)
            {
                return string.Empty;
            }

            try
            {
                var json = JsonConvert.SerializeObject(data);

                using var document = JsonDocument.Parse(json);

                // Preserve compatibility with the legacy response property.
                // Also support camelCase JSON serialization.
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (document.RootElement.TryGetProperty(
                            "AssistantReply",
                            out var reply))
                    {
                        return GetJsonStringValue(reply);
                    }

                    if (document.RootElement.TryGetProperty(
                            "assistantReply",
                            out var camelCaseReply))
                    {
                        return GetJsonStringValue(camelCaseReply);
                    }
                }

                return string.Empty;
            }
            catch (Newtonsoft.Json.JsonException)
            {
                return string.Empty;
            }
            catch (NotSupportedException)
            {
                return string.Empty;
            }
        }

        private static string GetJsonStringValue(JsonElement element)
        {
            return element.ValueKind switch
            {
                JsonValueKind.String => element.GetString() ?? string.Empty,
                JsonValueKind.Null => string.Empty,
                _ => element.ToString()
            };
        }


        #endregion
    }
}