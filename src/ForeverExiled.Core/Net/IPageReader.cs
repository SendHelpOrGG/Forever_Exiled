namespace ForeverExiled.Core.Net;

/// <summary>
/// The site's HTML for a page path, read the way the reader's own browser reads it.
/// </summary>
/// <remarks>
/// poe.ninja answers a browser and refuses a script: the same URL that renders a table in a tab
/// comes back 403 to an HTTP client, with the agent string, the client hints and the fetch metadata
/// of a Chrome tab already on the request. That is a check on the engine, not on the headers, so no
/// header this app can add will pass it - the page has to be read by something that renders.
///
/// This is the seam for that: the core asks for a path, and the app answers with the document as its
/// own embedded browser settled it. When no browser has been attached the core falls back to plain
/// HTTP, which is enough for the JSON endpoints and not for the pages.
/// </remarks>
public interface IPageReader
{
    /// <summary>False until a browser has been attached and can take a navigation.</summary>
    bool IsReady { get; }

    /// <summary>
    /// The rendered document for a path such as <c>poe1/builds/covens?skills=Flicker%20Strike</c>.
    /// Empty when the page could not be reached or settled; the caller reports that rather than
    /// pretending it read an empty table.
    /// </summary>
    /// <param name="rails">
    /// Whether to walk the page's own lists to their end before reading it. The cluster screen needs
    /// that - its gem rail is virtualized and the document only holds the rows on screen - and the eye
    /// census does not: it opens one gem at a time and reads the table, and a rail walk costs a fifth of
    /// a second a page and fills the log with rows nothing on that tab shows.
    /// </param>
    Task<string> ReadAsync(string relativePath, CancellationToken cancellationToken, bool rails = true);
}
