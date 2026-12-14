// Copyright (c) ppy Pty Ltd <contact@ppy.sh>. Licensed under the MIT Licence.
// See the LICENCE file in the repository root for full licence text.

using System;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using osu.Framework.Logging;
using typebeat.Game.Localisation;
using typebeat.Game.Online.API.Requests.Responses;

namespace typebeat.Game.Screens.Edit.Review
{
    /// <summary>
    /// Picks how to fetch an upload per listing: through the review copy routes (<see cref="InlineChartsReviewCopyFetcher"/>)
    /// when the listing carries <see cref="APIMapReviewList.OsuHistory"/>, which only a server with those routes sends, and as
    /// the whole package (<see cref="PackageReviewCopyFetcher"/>) otherwise. When the routes are busy (429 or 503) it waits a
    /// moment and asks once more, then fails saying the server is busy, for the player to try again shortly. It never falls
    /// back to the package then: that is a counted download of the whole map, which is what the routes' limit holds back.
    /// </summary>
    public class ChoosingReviewCopyFetcher : IReviewCopyFetcher
    {
        /// <summary>
        /// How long to wait before asking busy routes again.
        /// </summary>
        public static readonly TimeSpan DEFAULT_RETRY_DELAY = TimeSpan.FromSeconds(2);

        private readonly IReviewCopyFetcher routes;
        private readonly IReviewCopyFetcher package;
        private readonly TimeSpan retryDelay;

        /// <param name="routes">Fetches through the review copy routes.</param>
        /// <param name="package">Fetches the whole package, from any server.</param>
        /// <param name="retryDelay">How long to wait before asking busy routes again; <see cref="DEFAULT_RETRY_DELAY"/> when null.</param>
        public ChoosingReviewCopyFetcher(IReviewCopyFetcher routes, IReviewCopyFetcher package, TimeSpan? retryDelay = null)
        {
            this.routes = routes;
            this.package = package;
            this.retryDelay = retryDelay ?? DEFAULT_RETRY_DELAY;
        }

        public async Task<ReviewCopyFetch> FetchAsync(ReviewCopyFetchRequest request, CancellationToken cancellationToken)
        {
            if (request.Listing.OsuHistory == null)
                return await package.FetchAsync(request, cancellationToken).ConfigureAwait(false);

            try
            {
                return await routes.FetchAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (isBusy(e) && !cancellationToken.IsCancellationRequested)
            {
                Logger.Log($@"The review copy routes for set {request.SetId} are busy; asking again shortly.");
            }

            await Task.Delay(retryDelay, cancellationToken).ConfigureAwait(false);

            try
            {
                return await routes.FetchAsync(request, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception e) when (isBusy(e) && !cancellationToken.IsCancellationRequested)
            {
                Logger.Log($@"The review copy routes for set {request.SetId} are still busy.");
                throw new ReviewCopyException(ReviewCopyStrings.Busy.ToString(), e);
            }
        }

        private static bool isBusy(Exception e) => InlineChartsReviewCopyFetcher.StatusOf(e) is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable;
    }
}
