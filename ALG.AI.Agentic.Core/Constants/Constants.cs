namespace ALG.AI.Agentic.Core
{
    public static class Constants
    {
        public const string DB_SCHEMA_DATA = "[data].";
        public const string ERROR_SESSION_REQUEST = "The specified application or interface does not exist or it is inactive.";
        public const string SP_CHATINSERTSESSION = "[ai].[sp_ChatInsertSession]";
        public const string POWER_REVIEW_SEARCH_TOOL = "SELECT * FROM fn_power_review_search(@embedding, @city, @hotelName, @category, @categoryMin, @categoryMax, @keyword, @mode, @limit);";
        public const string SP_GET_PACKAGES_VIA_AI = "SP_GET_PACKAGES_VIA_AI";
        public const string SP_GETEXCURSIONS = "[dbo].[SP_GET_EXCURSION_DATA]";
        public const string SP_GET_ORIGINS = "[sp_GetOrigins]";
        public const string SP_GETDESTINATIONS = "[sp_GetDestinations]";
        public const string SP_GET_THEMES = "[sp_GetThemes]";
        public const string SP_GETAMENITIES = "[sp_GetAmenities]";
        public const string SP_GETACTIVITIES = "[sp_GetActivities]";
        public const string SP_GETHOTELAMENITIESLIST = "[sp_GetHotelAmenitiesList]";
        public const string SP_GETHOTELACTIVITIESLIST = "[sp_GetHotelActivitiesList]";
        public const string SP_GETCHATSESSIONS = "[data].[sp_GetChatSessions]";
        public const string SP_GETSETTINGBYKEY = "[data].[spGetSettingByKey]";
        public const string HotelImageBaseUrl = "https://beachfinder.cheapcaribbean.com/hotelimages/card";
        public const string CONTENT_SAFETY_DETECT_MSG = "That request falls outside what I can help with.";
        // Spec 0013: the reply for a prompt the PII check blocks.
        public const string PII_DETECT_MSG = "Sensitive information (PII) is found.";
        #region Activity Source
        public const string MAIN_REQUEST_SOURCE = "Main";
        public const string ACTIVITY_SOURCE_NAME = "ALG.AI.ChatService";
        #endregion
        #region Activity Names
        public const string MAINCHATCOMPLETIONACTIVITY = "MainShelly_GetChatCompletionFunctionAsync";
        public const string FLOATINGCHATCOMPLETIONACTIVITY = "FloatingShelly_GetChatCompletionFunctionAsync";
        public const string RESORTCHATCOMPLETIONACTIVITY = "ResortShelly_GetChatCompletionFunctionAsync";
        public const string GETSUGGESTIONPACKAGESACTIVITY = "GetSuggestionPackages";
        public const string GETPACKAGESSUMMARYACTIVITY = "GetPackagesSummary";
        public const string GETOPENAIRESPONSEACTIVITY = "GetOpenAIResponse";
        public const string GETIMAGECHATCOMPLETION = "GetHotelImageChatResponse";


        #endregion
        #region OpenInference Span Kinds
        public const string SPANKIND = "openinference.span.kind";
        public const string CHAIN = "CHAIN";
        public const string TOOL = "TOOL";
        public const string LLM = "LLM";
        public const string RETRIEVER = "RETRIEVER";
        #endregion
        #region Common Telemetry Tags
        public const string SESSIONID = "session.id";
        public const string USERID = "user.id";
        public const string INPUTVALUE = "input.value";
        public const string INPUTMIMETYPE = "input.mime_type";
        public const string QUERY = "query";
        public const string REQUESTORIGIN = "request.origin";
        public const string REQUESTSOURCE = "request.source";
        public const string CHATSUGGESTIONCODE = "chat.suggestion_code";
        public const string CONVERSATIONTURNTYPE = "conversation.turn_type";
        #endregion
        #region Mime Types
        public const string TEXTPLAIN = "text/plain";
        public const string APPLICATIONJSON = "application/json";
        #endregion
        #region Conversation Types
        public const string FREETEXTTURNTYPE = "free_text";
        public const string GUIDEDFLOWTURNTYPE = "guided_flow";
        #endregion
        #region PII
        public const string DETECTPIIACTIVITY = "DetectPII";
        public const string TOOLNAME = "tool.name";
        public const string TOOLTYPE = "tool.type";
        public const string AZUREPIIDETECTIONTOOL = "AzureAI-PII-Detection";
        public const string PIIDETECTORTOOLTYPE = "pii-detector";
        public const string PIIDETECTED = "pii.detected";
        public const string PIIDETECTEDMESSAGE = "PII Detected";
        public const string NOPIIMESSAGE = "No PII Detected";
        public const string OUTPUTVALUE = "output.value";
        public const string OUTPUTMIMETYPE = "output.mime_type";
        public const string RESPONSE = "response";
        public const string TRACESTATUS = "trace.status";
        public const string SUCCESS = "success";
        #endregion
        #region LLM Telemetry
        public const string LLMPROVIDER = "llm.provider";
        public const string LLMSYSTEM = "llm.system";
        public const string LLMMODELNAME = "llm.model_name";
        public const string LLMDEPLOYMENTNAME = "llm.deployment_name";
        public const string LLMREQUESTTYPE = "llm.request.type";
        public const string LLMOPERATION = "llm.operation";
        public const string LLMPROMPTTEMPLATE = "llm.prompt.template";
        public const string LLMREQUESTTEMPERATURE = "llm.request.temperature";
        public const string LLMTOKENPROMPT = "llm.token_count.prompt";
        public const string LLMTOKENCOMPLETION = "llm.token_count.completion";
        public const string LLMTOKENTOTAL = "llm.token_count.total";
        #endregion
        #region LLM Values
        public const string AZUREOPENAI = "azure-openai";
        public const string OPENAI = "openai";
        public const string GPT4O = "gpt-4o";
        public const string CHATCOMPLETION = "chat.completion";
        public const string CHATOPERATION = "chat";
        public const string TRAVELPACKAGEEXTRACTORPROMPT = "travel-package-extractor-v1";
        public const string SUMMARIZATION = "summarization";
        #endregion

        #region Retriever Telemetry

        public const string RETRIEVERNAME = "retriever.name";
        public const string RETRIEVERTYPE = "retriever.type";
        public const string RETRIEVALDESTINATION = "retrieval.destination";
        public const string RETRIEVALORIGIN = "retrieval.origin";
        public const string RETRIEVALLISTTYPE = "retrieval.list_type";
        public const string RETRIEVALLATENCYMS = "retrieval.latency_ms";
        public const string RETRIEVALCOUNT = "retrieval.count";
        public const string RETRIEVALSUCCESS = "retrieval.success";
        public const string RETRIEVEDDOCUMENTS = "retrieved_documents";

        #endregion

        #region Retriever Values
        public const string PACKAGERETRIEVER = "PackageRetriever";
        public const string TRAVELPACKAGESEARCH = "travel-package-search";
        #endregion

        #region Response Tags
        public const string PACKAGECOUNT = "package.count";
        public const string HASPACKAGES = "has.packages";
        public const string FUNCTIONCALL = "function.call";
        public const string ISFLOW = "is.flow";
        public const string RESPONSETYPE = "response.type";
        public const string RESPONSELENGTH = "response.length";
        public const string LATENCYMS = "latency_ms";

        #endregion

        #region Response Types

        public const string PACKAGESRESPONSETYPE = "packages";
        public const string TEXTRESPONSETYPE = "text";

        #endregion
        #region Hotel Telemetry

        public const string HOTELCODE = "hotel.code";
        public const string HOTELNAME = "hotel.name";
        public const string HOTELBRAND = "hotel.brand";

        #endregion
        #region Error Telemetry
        public const string FAILED = "failed";
        public const string ERRORTYPE = "error.type";
        public const string ERRORMESSAGE = "error.message";
        public const string TOXICITY_DETECT_MSG = "That request falls outside what I can help with.";
        #endregion
        // Agent
        public const string AGENTNAME = "agent.name";
        public const string SHELLY = "Shelly";

        public const string SERVERNAME = "ALG.AI.MCPServer.API";
        // Service
        public const string SERVICENAME = "service.name";
        public const string DEPLOYMENTENVIRONMENT = "deployment.environment";

        // Input
        public const string INPUTLENGTH = "input.length";
        public const string INPUTMESSAGECOUNT = "input.message_count";

        // LLM Request
        public const string LLMREQUESTTOOLSCOUNT = "llm.request.tools.count";

        // Output
        public const string OUTPUTLENGTH = "output.length";

        // Response
        public const string RESPONSEFALLBACK = "response.fallback";

        // MCP Tools
        public const string MCPTOOLSCALLED = "mcp.tools.called";
        public const string MCPTOOLSCOUNT = "mcp.tools.count";
        #region MCP Registry Activities
        public const string MCPTOOLREGISTRYINITIALIZATION = "McpToolRegistry.Initialize";
        public const string MCPTOOLDISCOVERY = "McpToolRegistry.DiscoverTools";
        public const string MCPTOOLREGISTRATION = "McpToolRegistry.RegisterTool";
        // MCP Registry Tags
        public const string MCP_SERVER_NAME = "mcp.server.name";
        public const string MCP_SERVER_URL = "mcp.server.url";
        public const string MCP_SERVER_COUNT = "mcp.server.count";
        public const string MCP_TOOL_DISCOVERED_COUNT = "mcp.tool.discovered_count";
        public const string MCP_TOOL_REGISTERED_COUNT = "mcp.tool.registered_count";
        public const string MCP_TOOL_NAME = "mcp.tool.name";
        public const string MCP_TOOL_VALIDATION_ENABLED = "mcp.tool.validation_enabled";
        #endregion  MCP Registry Activities

        #region MCP Tool Validation Activity
        public const string MCPTOOLVALIDATION = "McpToolValidator.Validate";
        // MCP Tool Validation Tags
        public const string MCP_TOOL_VALIDATION_STATUS = "mcp.tool.validation_status";
        public const string MCP_TOOL_VALIDATION_SKIPPED = "mcp.tool.validation_skipped";
        public const string MCP_TOOL_REQUIRED_COUNT = "mcp.tool.required_count";
        public const string MCP_TOOL_VALIDATION_FAILURE_REASON = "mcp.tool.validation_failure_reason";
        public const string MCP_TOOL_VALIDATION_FAILED_PARAMETER = "mcp.tool.validation_failed_parameter";
        #endregion MCP Tool Validation Activity

        #region MCP Tool Execution Activity

        public const string MCPTOOLEXECUTION = "McpTool.Execute";
        public const string MCP_TOOL_EXECUTION_STATUS = "mcp.tool.execution_status";

        #endregion

        #region Turn Step Timing Activity

        public const string TURNSTEPACTIVITY = "Shelly.TurnStep";
        public const string TURNSTEP = "shelly.step";

        #endregion

        #region Model Name
        #endregion
        public const string SP_INSERTRESORTCHATRESPONSE = "[ai].[sp_InsertResortChatResponse]";
        public const string SP_INSERTCHATRESPONSE = "[ai].[sp_InsertChatResponse]";
        public const string SP_INSERTCHATPROMPT = "[ai].[sp_InsertChatPrompt]";
    }
}