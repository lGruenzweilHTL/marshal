## MODIFIED Requirements

### Requirement: Full text by article id
`rss.fetch_full_text(articleId)` SHALL look up the article's link from FreshRSS and extract readable text with SmartReader. It SHALL NOT accept a URL argument. It SHALL NOT connect to loopback, private, link-local or other non-public addresses, also after redirects.

#### Scenario: URL argument rejected
- **WHEN** the model passes a URL instead of an article id
- **THEN** the tool fails validation and no HTTP request to that URL is made

#### Scenario: Link into the LAN
- **WHEN** an article links to, redirects to, or has a name that resolves to a private address
- **THEN** no connection to that address is made and the tool returns an error
