using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Mailosaur.Models;
using Mailosaur.Operations;
using Xunit;
using Xunit.Sdk;

namespace Mailosaur.Test
{
    public sealed class PollingTests : IDisposable
    {
        private const int Always = int.MaxValue;
        private static readonly byte[] ImageBytes = { 0x89, 0x50, 0x4E, 0x47 };

        private readonly List<int> _waits = new List<int>();
        private DateTime _now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        private ScriptedHandler _handler;
        private HttpClient _httpClient;

        public void Dispose()
        {
            _httpClient?.Dispose();
            _handler?.Dispose();
        }

        [Fact]
        public async Task SearchWaits1000MsWhenThereIsNoDelayHeader()
        {
            var result = await Search(null, emptyResponses: 1);

            AssertWaits(1000);
            Assert.Equal(2, _handler.Requests);
            Assert.Equal("match", Assert.Single(result.Items).Id);
        }

        [Fact]
        public async Task SearchWaitsASubSecondDelayAsGiven()
        {
            var result = await Search("500", emptyResponses: 1);

            AssertWaits(500);
            Assert.Equal(2, _handler.Requests);
            Assert.Equal("match", Assert.Single(result.Items).Id);
        }

        [Fact]
        public async Task SearchWaitsADelayOverOneSecondAsGiven()
        {
            var result = await Search("1500", emptyResponses: 1);

            AssertWaits(1500);
            Assert.Equal(2, _handler.Requests);
            Assert.Equal("match", Assert.Single(result.Items).Id);
        }

        [Fact]
        public async Task SearchUsesEachListedDelayInTurnThenRepeatsTheLast()
        {
            var result = await Search("1000,2000,3000", emptyResponses: 4);

            AssertWaits(1000, 2000, 3000, 3000);
            Assert.Equal(5, _handler.Requests);
            Assert.Equal("match", Assert.Single(result.Items).Id);
        }

        [Fact]
        public async Task SearchStopsBeforeAWaitThatWouldPassTheTimeout()
        {
            var result = await Search("1000,2000,3000", emptyResponses: Always, timeout: 5000, errorOnTimeout: false);

            AssertWaits(1000, 2000);
            Assert.Equal(3, _handler.Requests);
            Assert.Empty(result.Items);
        }

        [Fact]
        public async Task SearchThrowsATimeoutErrorWhenNothingMatchesInTime()
        {
            var error = await Assert.ThrowsAsync<MailosaurException>(
                () => Search("1000,2000,3000", emptyResponses: Always, timeout: 5000));

            AssertWaits(1000, 2000);
            Assert.Equal(3, _handler.Requests);
            Assert.Equal("search_timeout", error.ErrorType);
        }

        [Fact]
        public async Task SearchTreatsADelayThatIsNotANumberAs1000Ms()
        {
            var result = await Search("abc,,+500,-500,1500", emptyResponses: 5);

            AssertWaits(1000, 1000, 1000, 1000, 1500);
            Assert.Equal(6, _handler.Requests);
            Assert.Equal("match", Assert.Single(result.Items).Id);
        }

        [Fact]
        public async Task SearchStillWaitsWhenTheWaitEndsExactlyAtTheTimeout()
        {
            var result = await Search("1000,2000,3000", emptyResponses: Always, timeout: 6000, errorOnTimeout: false);

            AssertWaits(1000, 2000, 3000);
            Assert.Equal(4, _handler.Requests);
            Assert.Empty(result.Items);
        }

        [Fact]
        public async Task SearchMeasuresElapsedTimeInMilliseconds()
        {
            var result = await Search("700,1500", emptyResponses: Always, timeout: 2000, errorOnTimeout: false);

            AssertWaits(700);
            Assert.Equal(2, _handler.Requests);
            Assert.Empty(result.Items);
        }

        [Fact]
        public async Task SearchReadsTheDelayFromTheLatestResponse()
        {
            var result = await Search(request => request switch
            {
                1 => Empty("500"),
                2 => Empty("1500"),
                _ => Match(null),
            });

            AssertWaits(500, 1500);
            Assert.Equal(3, _handler.Requests);
            Assert.Equal("match", Assert.Single(result.Items).Id);
        }

        [Fact]
        public async Task PreviewWaits1000MsWhenThereIsNoDelayHeader()
        {
            var bytes = await GetPreview(null, pendingResponses: 1);

            AssertWaits(1000);
            Assert.Equal(2, _handler.Requests);
            Assert.Equal(ImageBytes, bytes);
        }

        [Fact]
        public async Task PreviewWaitsASubSecondDelayAsGiven()
        {
            var bytes = await GetPreview("500", pendingResponses: 1);

            AssertWaits(500);
            Assert.Equal(2, _handler.Requests);
            Assert.Equal(ImageBytes, bytes);
        }

        [Fact]
        public async Task PreviewWaitsADelayOverOneSecondAsGiven()
        {
            var bytes = await GetPreview("1500", pendingResponses: 1);

            AssertWaits(1500);
            Assert.Equal(2, _handler.Requests);
            Assert.Equal(ImageBytes, bytes);
        }

        [Fact]
        public async Task PreviewUsesEachListedDelayInTurnThenRepeatsTheLast()
        {
            var bytes = await GetPreview("1000,2000,3000", pendingResponses: 4);

            AssertWaits(1000, 2000, 3000, 3000);
            Assert.Equal(5, _handler.Requests);
            Assert.Equal(ImageBytes, bytes);
        }

        [Fact]
        public async Task PreviewTreatsADelayThatIsNotANumberAs1000Ms()
        {
            var bytes = await GetPreview("abc,,+500,-500,1500", pendingResponses: 5);

            AssertWaits(1000, 1000, 1000, 1000, 1500);
            Assert.Equal(6, _handler.Requests);
            Assert.Equal(ImageBytes, bytes);
        }

        [Fact]
        public async Task PreviewThrowsATimeoutErrorWhenThePreviewIsNotReadyInTime()
        {
            var error = await Assert.ThrowsAsync<MailosaurException>(
                () => GetPreview("60000", pendingResponses: Always));

            AssertWaits(60000, 60000);
            Assert.Equal(3, _handler.Requests);
            Assert.Equal("preview_timeout", error.ErrorType);
        }

        [Fact]
        public async Task PreviewMeasuresElapsedTimeInMilliseconds()
        {
            var error = await Assert.ThrowsAsync<MailosaurException>(
                () => GetPreview("60700,59500", pendingResponses: Always));

            AssertWaits(60700);
            Assert.Equal(2, _handler.Requests);
            Assert.Equal("preview_timeout", error.ErrorType);
        }

        [Fact]
        public async Task PreviewReadsTheDelayFromTheLatestResponse()
        {
            var bytes = await GetPreview(request => request switch
            {
                1 => Pending("500"),
                2 => Pending("1500"),
                _ => Ready(null),
            });

            AssertWaits(500, 1500);
            Assert.Equal(3, _handler.Requests);
            Assert.Equal(ImageBytes, bytes);
        }

        private void AssertWaits(params int[] expected) => Assert.Equal(expected, _waits);

        private Task<MessageListResult> Search(string delay, int emptyResponses, int timeout = 60000, bool? errorOnTimeout = null)
            => Search(request => request <= emptyResponses ? Empty(delay) : Match(delay), timeout, errorOnTimeout);

        private Task<MessageListResult> Search(Func<int, HttpResponseMessage> script, int timeout = 60000, bool? errorOnTimeout = null)
        {
            Respond(script);
            var messages = WithFakeTime(new Messages(_httpClient));
            var criteria = new SearchCriteria { SentTo = "someone@abcd1234.mailosaur.net" };

            return errorOnTimeout.HasValue
                ? messages.SearchAsync("abcd1234", criteria, timeout: timeout, errorOnTimeout: errorOnTimeout.Value)
                : messages.SearchAsync("abcd1234", criteria, timeout: timeout);
        }

        private Task<byte[]> GetPreview(string delay, int pendingResponses)
            => GetPreview(request => request <= pendingResponses ? Pending(delay) : Ready(delay));

        private Task<byte[]> GetPreview(Func<int, HttpResponseMessage> script)
        {
            Respond(script);
            var files = WithFakeTime(new Files(_httpClient));

            return files.GetPreviewAsync("preview-id");
        }

        private T WithFakeTime<T>(T operation) where T : OperationBase
        {
            operation.Delay = ms =>
            {
                _waits.Add(ms);
                _now = _now.AddMilliseconds(ms);
                return Task.CompletedTask;
            };
            operation.UtcNow = () => _now;
            return operation;
        }

        private void Respond(Func<int, HttpResponseMessage> script)
        {
            _handler = new ScriptedHandler(script);
            _httpClient = new HttpClient(_handler, disposeHandler: false)
            {
                BaseAddress = new Uri("https://mailosaur.test/")
            };
        }

        private static HttpResponseMessage Empty(string delay)
            => Response(HttpStatusCode.OK, Json("{\"items\":[]}"), delay);

        private static HttpResponseMessage Match(string delay)
            => Response(HttpStatusCode.OK, Json("{\"items\":[{\"id\":\"match\"}]}"), delay);

        private static HttpResponseMessage Pending(string delay)
            => Response(HttpStatusCode.Accepted, new ByteArrayContent(Array.Empty<byte>()), delay);

        private static HttpResponseMessage Ready(string delay)
            => Response(HttpStatusCode.OK, new ByteArrayContent(ImageBytes), delay);

        private static StringContent Json(string body)
            => new StringContent(body, Encoding.UTF8, "application/json");

        private static HttpResponseMessage Response(HttpStatusCode status, HttpContent content, string delay)
        {
            var response = new HttpResponseMessage(status) { Content = content };

            if (delay != null)
                response.Headers.TryAddWithoutValidation("x-ms-delay", delay);

            return response;
        }

        private sealed class ScriptedHandler : HttpMessageHandler
        {
            private const int MaxRequests = 20;
            private readonly Func<int, HttpResponseMessage> _script;

            public ScriptedHandler(Func<int, HttpResponseMessage> script)
            {
                _script = script;
            }

            public int Requests { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                if (++Requests > MaxRequests)
                    throw new XunitException($"The fake API received more than {MaxRequests} requests, so polling did not stop at the timeout.");

                return Task.FromResult(_script(Requests));
            }
        }
    }
}
