using System;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data.ApiInterface;
using MementoMori.Ortega.Share;

namespace MementoMori.Api.Infrastructure
{
    /// <summary>
    /// Ortega API invoker
    /// Uses NetworkManager to dynamically call the Ortega API
    /// </summary>
    [RegisterScoped]
    [AutoConstructor]
    public partial class OrtegaInvoker
    {
        private readonly AccountManager _accountManager;
        private readonly AccountService _accountService;

        /// <summary>
        /// Dynamically call the Ortega API
        /// </summary>
        /// <param name="userId">User ID</param>
        /// <param name="requestJson">Request JSON string</param>
        /// <param name="requestType">Request type</param>
        /// <param name="responseType">Response type</param>
        /// <returns>Response object</returns>
        public async Task<object> InvokeAsync(long userId, string requestJson, Type requestType, Type responseType)
        {
            // Get the account context
            var accountContext = await _accountManager.GetOrCreateAsync(userId);
            if (accountContext == null)
            {
                throw new InvalidOperationException($"Account context not found for user {userId}");
            }

            // Deserialize the request object
            var request = DeserializeRequest(requestJson, requestType);

            try
            {
                return await SendRequestDynamic(accountContext.NetworkManager, request, requestType, responseType);
            }
            catch (NetworkManager.ApiErrorException e) when (e.ErrorCode == ErrorCode.CommonNoSession)
            {
                // The game server kicked the session (common during auto jobs); log in again and retry once when the web page is opened, otherwise everything shows 0
                var login = await _accountService.LoginAsync(userId, accountContext.AccountInfo.ClientKey);
                if (!login.Success) throw;
                return await SendRequestDynamic(accountContext.NetworkManager, request, requestType, responseType);
            }
        }

        /// <summary>
        /// Deserialize the request
        /// </summary>
        private object DeserializeRequest(string json, Type requestType)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(json) || json == "{}")
                {
                    // If the request body is empty, create a default instance
                    return Activator.CreateInstance(requestType)!;
                }

                var options = new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                };
                
                return JsonSerializer.Deserialize(json, requestType, options)!;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException($"Failed to deserialize request of type {requestType.Name}", ex);
            }
        }

        /// <summary>
        /// Dynamically call NetworkManager.SendRequest<TReq, TResp>
        /// </summary>
        private async Task<object> SendRequestDynamic(NetworkManager networkManager, object request, Type requestType, Type responseType)
        {
            try
            {
                // Get the SendRequest generic method
                var sendRequestMethod = typeof(NetworkManager)
                    .GetMethod("SendRequest", BindingFlags.Public | BindingFlags.Instance);

                if (sendRequestMethod == null)
                {
                    throw new InvalidOperationException("SendRequest method not found in NetworkManager");
                }

                // Create the generic method: SendRequest<TReq, TResp>
                var genericMethod = sendRequestMethod.MakeGenericMethod(requestType, responseType);

                // Invoke the method, parameters: (request, userDataCallback = null)
                var task = (Task)genericMethod.Invoke(networkManager, new[] { request, null })!;
                await task;

                // Get the result of Task<T>
                var resultProperty = task.GetType().GetProperty("Result");
                if (resultProperty == null)
                {
                    throw new InvalidOperationException("Failed to get result from Task");
                }

                return resultProperty.GetValue(task)!;
            }
            catch (TargetInvocationException ex)
            {
                // Unwrap TargetInvocationException and throw the real exception
                throw ex.InnerException ?? ex;
            }
            catch (Exception ex) when (ex is not NetworkManager.ApiErrorException)
            {
                throw new InvalidOperationException($"Failed to invoke SendRequest for {requestType.Name}", ex);
            }
        }
    }
}
