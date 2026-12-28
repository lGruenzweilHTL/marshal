# rss Specification

## Purpose
News from FreshRSS: the client, RSS tools, full text by article id only, and the digest as a skill and template.

## Requirements

### Requirement: FreshRSS client
The system SHALL access FreshRSS through its Google Reader-compatible API (`/api/greader.php`) with username and API password (`apiPasswordSecret`), using `continuation` for pagination.

#### Scenario: Pagination
- **WHEN** more unread items exist than one page holds
- **THEN** the client follows `continuation` until the requested limit is reached

### Requirement: RSS tools
The system SHALL provide safe tools `rss.list_feeds`, `rss.list_categories`, `rss.get_unread(category?, since?, limit)`, `rss.get_article(id)`, `rss.search(query)`, `rss.mark_read(ids)` and `rss.fetch_full_text(articleId)`. Article content SHALL be `untrustedOutput`. Subscribe, unsubscribe and delete SHALL NOT exist.

#### Scenario: Mark read
- **WHEN** `rss_mark_read` is called with two ids
- **THEN** both items are marked read without confirmation

### Requirement: Full text by article id
`rss.fetch_full_text(articleId)` SHALL look up the article's link from FreshRSS and extract readable text with SmartReader. It SHALL NOT accept a URL argument. It SHALL NOT connect to loopback, private, link-local or other non-public addresses, also after redirects.

#### Scenario: URL argument rejected
- **WHEN** the model passes a URL instead of an article id
- **THEN** the tool fails validation and no HTTP request to that URL is made

#### Scenario: Link into the LAN
- **WHEN** an article links to, redirects to, or has a name that resolves to a private address
- **THEN** no connection to that address is made and the tool returns an error

### Requirement: Digest as skill and template
The RSS digest used by the briefing SHALL be shipped as files only: a skill `rss-digest` (fetch unread since last digest, score, pick top N, fetch full text, summarize and cluster, produce short and long versions, mark processed items read) and a template `rss-scorer` (`fast` tier, no tools) used via `agent.delegate` for relevance scoring against interests from memory. There SHALL be no RSS-digest-specific code.

#### Scenario: Scoring by subagent
- **WHEN** a run follows the `rss-digest` skill
- **THEN** scoring happens through `agent_delegate` with template `rss-scorer`
