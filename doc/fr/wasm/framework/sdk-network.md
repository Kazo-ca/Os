> [English version](../../../en/wasm/framework/sdk-network.md)

# Réseau dans le SDK

## Objet

Une app accède au réseau uniquement par le SDK (ADR 0055, ADR 0056 section 6) :
résolution de noms, ping, HTTP et sondage de ports TCP. L'OS décide seul quel
réseau sert une requête : le réseau simulé d'abord, puis, si l'hôte n'y existe
pas, le réseau réel par le proxy du serveur optionnel, quand c'est permis et
possible. L'app ne voit ni le jeton d'accès, ni l'adresse du serveur, ni même
s'il existe un serveur.

Ce document décrit les façades `KazoDns`, `KazoPing`, `KazoHttpClient`,
`KazoTcpClient` et `KazoClientWebSocket`, la passerelle `IAppNetworkGateway` qui les porte et son
implémentation `AppNetworkGateway` dans Platform Core. Il a été écrit par le
chantier `rebuild/4-sdk-network` (ADR 0058).

## Architecture

```text
App (Browser, ping, curl, cat, nmap)
  └─ KazoDns / KazoPing / KazoHttpClient / KazoTcpClient     (Kazo.Os.AppSdk.Net)
       └─ KazoExecutionContext.Current.Network : IAppNetworkGateway
            └─ AppNetworkGateway                             (Platform.Core/Network)
                 ├─ capacité (ICapabilityChecker de l'instance)
                 ├─ ISimulatedNetworkService                 (toujours essayé en premier)
                 └─ repli réel : IServerConnectionService + IProxyClient
                      (seulement si network.real.access, serveur connecté, jeton valide)
```

| Type | Projet | Rôle |
|---|---|---|
| `IAppNetworkGateway` | `Kazo.Os.AppSdk` (`Net/`) | Passerelle de l'instance : `ResolveAsync`, `ReverseLookupAsync`, `PingAsync`, `SendAsync`, `ProbeTcpAsync`, `DetectOperatingSystemAsync`, puis `ConnectTcpAsync`, `ConnectUdpAsync` (ADR 0102) et `ConnectWebSocketAsync` (ADR 0235 §1). Les échecs réseau sont un résultat (`KazoNetworkResult<T>`, `KazoNetworkError`), jamais une exception. |
| `IAppExecutionContext.Network` | `Kazo.Os.AppSdk` | Membre avec une implémentation par défaut « non prise en charge », pour que les contextes existants compilent. |
| `KazoDns`, `KazoPing`, `KazoHttpClient`, `KazoCookieContainer`, `KazoTcpClient` | `Kazo.Os.AppSdk` (`Net/`) | Façades calquées sur `System.Net` : elles lisent le contexte ambiant (ADR 0043) et lèvent les exceptions de .NET. |
| `AppNetworkGateway` | `Kazo.Os.Platform.Core` (`Network/`) | Implémentation de confiance : capacités, réseau simulé, décision du repli réel, jeton du serveur. Construite par `AppExecutionContextFactory` pour chaque instance. |

`AppExecutionContextFactory` reçoit `ISimulatedNetworkService`,
`IServerConnectionService` et `IProxyClient` (paramètres optionnels). Sans réseau
simulé, `Network` lève `NotSupportedException` ; sans serveur ni proxy, le repli
réel est simplement absent.

Depuis `web/3-listener-dns`, `AppNetworkGateway` passe d'abord par le
résolveur local `kazodns` (`/etc/hosts`, loopback, apps web, sites hébergés) :
une cible locale est servie par la table des ports de l'OS, sur `lo`, et un nom
`.hack` n'est jamais relayé au vrai réseau. Voir
[`listening-ports-and-dns.md`](listening-ports-and-dns.md).

## Capacités

| Opération | Capacité | Sans la capacité |
|---|---|---|
| DNS, ping, `GET`, `HEAD`, sondage de ports, détection d'OS | `network.simulated.read` (normale) | `UnauthorizedAccessException` (interne : `AppGatewayAccessDeniedException`) |
| `POST` et toute autre méthode HTTP, socket TCP ou UDP (`ConnectAsync`) | `network.simulated.write` (normale) | idem |
| Repli sur le réseau réel | `network.real.access` (dangereuse), vérifiée aussi par le serveur (ADR 0102 §4) | aucun repli : « hôte introuvable » |
| Identité de flux, décisions et journal du relais (`FlowIdentity`, `KazoRelayIdentities`, `KazoRelayAudit`) | être une Feature et tenir `network.real.access` (ADR 0255, ADR 0292 §1) | `UnauthorizedAccessException` |
| WebSocket vers un vrai serveur (`KazoClientWebSocket`) | `network.real.access` (dangereuse), la même que pour le relais (ADR 0235 §1) | `UnauthorizedAccessException` |
| Requête directe vers un service web (`KazoDirectHttpClient`) | `network.direct.access` (dangereuse) et un hôte déclaré dans `directNetworkHosts` (ADR 0282 §4) | `UnauthorizedAccessException` |
| Écouter un port (`KazoHttpListener`) hors de ses `web.urls` | `network.listen` (normale), plus `network.listen.privileged` (dangereuse) sous 1024 | `UnauthorizedAccessException` |

Les classements sont inchangés (ADR 0049). Une app système reçoit ses capacités
d'office.

## Usage

```csharp
IPAddress[] ips = await KazoDns.GetHostAddressesAsync("hackmail.com");      // SocketException(HostNotFound) si inconnu
KazoHostEntry entry = await KazoDns.GetHostEntryAsync(IPAddress.Parse("192.168.1.90"));

KazoPingReply reply = await KazoPing.SendAsync("hackersearch.net");          // KazoPingException si le nom ne résout pas
// reply.Status : Success, DestinationHostUnreachable, TimedOut ; reply.RoundtripTime : TimeSpan

using KazoHttpClient http = new(cookies);                                    // KazoCookieContainer gardé par l'app
KazoHttpResponse page = await http.GetAsync("https://hackmail.com/inbox");
KazoHttpResponse login = await http.PostAsync("https://hackmail.com/login", [new("username", "agent")]);
KazoHttpResponse put = await http.PutAsync("https://api.hack/items/7", KazoJsonContent.FromJson("{\"done\":true}"));
// page.StatusCode, ReasonPhrase, RequestUri (finale), Headers, ContentType, Content (texte),
// ContentBytes (octets), Page (site historique), RedirectCount — corps HTTP : http-bodies.md

IReadOnlyList<KazoPortProbeResult> ports = await KazoTcpClient.ProbeAsync("10.0.0.5", 1, 1024);
KazoOsFingerprint? os = await KazoTcpClient.DetectOperatingSystemAsync("10.0.0.5");
```

Comportement HTTP :

- les redirections sont suivies (10 au plus) ; un `POST` redirigé par 301 ou
  302 continue en `GET`, 303 change toute méthode sauf `HEAD` en `GET`, 307 et
  308 gardent la méthode et le corps, comme un navigateur et `HttpClient`
  (ADR 0074 §1, [`http-bodies.md`](http-bodies.md)) ;
- les cookies posés en route sont rangés dans le `KazoCookieContainer` du client
  (le navigateur en a un par fenêtre) ; un en-tête `Cookie` mis dans
  `DefaultRequestHeaders` est envoyé avec eux (il gagne sur un cookie de même
  nom), sur l'hôte demandé seulement, et n'est jamais rangé (ADR 0089) ;
- un statut d'erreur (404, 500) est une réponse, pas une exception ;
  `EnsureSuccessStatusCode` et `GetStringAsync` lèvent `HttpRequestException` ;
- aucune réponse (hôte inconnu, hôte éteint, trop de redirections) lève
  `KazoHttpRequestException`, qui hérite de `HttpRequestException` et porte
  `NetworkError` et `ErrorCode` (`ERR_NAME_NOT_RESOLVED`…, affiché par le
  navigateur) ;
- toute méthode porte un corps typé (`KazoHttpContent`) et toute réponse rend
  ses octets avec leur `Content-Type` ([`http-bodies.md`](http-bodies.md)) ;
- le corps d'une page d'un site historique est son rendu texte
  (`SimulatedPageTextFormatter`, `text/plain`), celui qu'affichent `curl` et
  `cat` ; la page structurée reste dans `Page` pour le navigateur.

## Repli sur le réseau réel

L'OS ne tente le réseau réel que si l'hôte n'existe pas dans le réseau simulé,
que l'app a `network.real.access`, que le serveur optionnel est connecté et que
`EnsureAccessTokenAsync` rend un jeton. Depuis `v3/10-server-proxy`
(ADR 0102, 0108, [`server-network-relay.md`](../dev/server-network-relay.md)), le
serveur vérifie aussi l'accord de son côté et relaie :

| Appel | Relais réel |
|---|---|
| `GET`, `POST`, `PUT`, `PATCH`, `DELETE`, `OPTIONS`… | requête du proxy avec le corps de la requête (taille et hash vérifiés) et celui de la réponse |
| `HEAD` | requête du proxy sans corps de réponse |
| `KazoPing.SendAsync` | `HEAD` chronométré : un navigateur ne peut pas envoyer d'ICMP ; `Address` vaut `null` |
| `KazoTcpClient.ProbeAsync` sur **un seul** port | sondage TCP du proxy (ADR 0035) ; une plage n'est jamais relayée |
| `KazoTcpClient.ConnectAsync` | flux TCP en WebSocket (`KazoNetworkStream`) |
| `KazoUdpClient.ConnectAsync` | datagrammes UDP en WebSocket |
| DNS, détection d'OS | jamais : « hôte introuvable » |

Une erreur du proxy devient, pour HTTP, l'erreur que montrerait un navigateur
(ADR 0210 §6) : `BlockedByAdministrator` (`ERR_BLOCKED_BY_ADMINISTRATOR`) pour
un port, une adresse ou une app que l'opérateur n'autorise pas, `TimedOut`
(`ERR_TIMED_OUT`) pour un délai dépassé, `ConnectionRefused`,
`HostUnreachable` ou `TooManyRedirects` quand le relais le dit, sinon
`ConnectionFailed`. Le sondage TCP donne `ConnectionFailed` et un ping
`TimedOut`. Un refus à l'ouverture d'un socket devient l'erreur
d'une vraie pile (`SocketException` : `ConnectionRefused`, `HostUnreachable`
ou `HostNotFound`, table dans `server-network-relay.md`).

### État du relais (ADR 0278)

Une app qui a `network.real.access` sait, **sans essayer**, si le relais du
serveur Kazo peut porter ses connexions, sans avoir besoin de
`server.connection.manage` :

```csharp
KazoRelayState state = await KazoRealNetwork.GetRelayStateAsync();
bool viaServer = state.Status == KazoRelayStatus.Ready;   // montrer l'option « par le serveur Kazo »
KazoRealNetwork.RelayStateChanged += (_, changed) => Refresh(changed);
```

| `KazoRelayStatus` | Sens |
|---|---|
| `NoServer` | aucun serveur connecté, pas de jeton, ou le serveur ne répond pas |
| `RelayDisabled` | l'opérateur a arrêté le relais (`KazoServerRelayPolicy.Enabled` faux) |
| `GrantPending` | le serveur n'a pas encore reçu l'autorisation de l'app (ADR 0233) |
| `Ready` | le relais marche ; `TcpBlockedPorts` et `UdpBlockedPorts` donnent les ports que l'opérateur bloque |

- L'OS garde la politique du serveur 30 secondes pour tout l'appareil et la
  relit quand la connexion au serveur change ou qu'un accord est synchronisé.
  L'app ne voit rien d'autre de la politique.
- `RelayStateChanged` part quand l'état change, jamais à chaque lecture. Il
  n'est pas porté dans un Web Worker : une app là relit l'état.
- Sans `network.real.access`, `GetRelayStateAsync` et l'abonnement lèvent
  `UnauthorizedAccessException`.
- L'état peut changer entre la lecture et l'appel : un échec dit quand même
  pourquoi. `KazoTcpClient` et `KazoUdpClient` lèvent toujours une
  `SocketException` avec le même `SocketError` qu'avant ; c'est maintenant une
  `KazoRelayException` dont `Reason` vaut `RelayNoServer`, `RelayDisabled`,
  `RelayGrantPending` ou `BlockedByAdministrator` (port bloqué).
  `KazoHttpRequestException.NetworkError` porte les mêmes valeurs
  (`ERR_KAZO_RELAY_NO_SERVER`, `ERR_KAZO_RELAY_DISABLED`,
  `ERR_KAZO_RELAY_GRANT_PENDING`). Un nom du domaine simulé refusé par le
  relais reste `HostNotFound`.
- `curl`, `wget`, `cat` et les pages d'erreur du Navigateur disent ces raisons.
- Une app qui s'en sert demande la version de l'OS qui apporte l'API
  (`sdkCompatibility`).

### Vrais sites en HTTP : redirections, cookies, source (ADR 0210)

- L'OS demande au serveur de **ne pas suivre** les redirections
  (`ProxyHttpRequest.FollowRedirects = false`) et suit les sauts lui-même,
  comme pour le réseau simulé : chaque saut envoie les cookies du
  `KazoCookieContainer` pour l'hôte et range les `Set-Cookie` de la réponse.
- Un `Set-Cookie` avec `Domain=exemple.com` est gardé sous la clé
  `.exemple.com` et envoyé à ce domaine et à ses sous-domaines
  (`KazoCookieContainer.DomainMatches`). `Max-Age=0` ou un `Expires` passé
  l'efface ; `Path`, `Secure`, `HttpOnly` et `SameSite` ne sont pas gardés.
- `KazoHttpResponse.Source` dit d'où vient la réponse finale : `Simulated`,
  `LocalSite` (site de cette machine) ou `RealNetwork` (relais). Elle ne dit
  rien du serveur ni de son jeton.
- `HttpProxyClient` garde au plus 6 appels du relais en cours pour tout l'OS et
  retente 3 fois un refus `QUOTA_EXCEEDED` ; un appel HTTP attend jusqu'à 30 s.

### Sockets TCP et UDP

`KazoTcpClient.ConnectAsync(host, port)` rend un `KazoNetworkStream`
(`ReadAsync`, `WriteAsync`, `RemoteEndPoint`, `0` lu quand la cible a fermé) ;
`KazoUdpClient.ConnectAsync(host, port)` rend un socket UDP « connecté »
(`SendAsync`, `ReceiveAsync` → `KazoUdpReceiveResult`, 65 507 octets au
plus). Les deux demandent `network.simulated.write`. Le réseau simulé n'a pas
de flux bruts : un hôte qu'il connaît, ou cette machine, refuse la connexion.
Les appels synchrones lèvent `NotSupportedException`.

`KazoTcpClient.ConnectAsync(host, port, new KazoTcpConnectOptions { UseTls = true }, ct)`
demande au relais du serveur d'ouvrir TLS vers la cible (ADR 0235 §2) :
l'app lit et écrit du texte en clair, le certificat est vérifié par le serveur
contre `TargetHost` (le `host` par défaut). Un certificat refusé lève
`AuthenticationException`, comme `SslStream` ; `IsEncrypted`, `TlsProtocol`
(`TLS 1.3`) et `RemoteCertificateSubject` disent ce qui a été négocié. Sans
serveur, l'hôte n'est pas trouvé (`KazoRelayException`, `Reason` =
`RelayNoServer`). Détails : [relais réseau](../dev/server-network-relay.md#tls-ouvert-par-le-relais-adr-0235-2).

### Identités de flux d'une Feature (ADR 0255)

Une **Feature** qui tient `network.real.access` peut ranger chaque connexion
relayée sous une identité de flux (1 à 128 caractères parmi
`A-Z a-z 0-9 . _ : -`), et décider pour chaque identité ce que le relais laisse
passer. Une app ordinaire qui pose une identité reçoit
`UnauthorizedAccessException` (ADR 0292 §1).

```csharp
// Décision « toujours » pour une identité, limitée à une cible.
await KazoRelayIdentities.DecideAsync(new KazoRelayIdentityDecision("bouteille:bureau:explorer.exe", Allow: true)
{
    Scope = ["exemple.com:443"],          // vide : toute cible ; au plus 64 hôte:port
    Duration = KazoRelayDecisionDuration.Always, // Session et ProgramEnd exigent ExpiresUtc (24 h au plus)
    MaxStreams = 2,                        // plafonné par l'appareil ; 2 par défaut
});

try
{
    await using KazoNetworkStream stream = await KazoTcpClient.ConnectAsync("exemple.com", 443,
        new KazoTcpConnectOptions { FlowIdentity = "bouteille:bureau:explorer.exe" }, ct);
}
catch (KazoRelayException refused) when (refused.Reason == KazoNetworkError.RelayIdentityUndecided)
{
    // 4004 : aucune décision sur ce serveur (serveur neuf, décision révoquée) :
    // renvoyer la règle « toujours » gardée par la Feature, ou demander à l'usager.
}

await KazoRelayIdentities.RevokeAsync("bouteille:bureau:explorer.exe");
IReadOnlyList<KazoRelayAuditEntry> journal = await KazoRelayAudit.ReadAsync("bouteille:bureau:explorer.exe");
```

- Refus d'un flux : `KazoRelayException` avec `SocketError.AccessDenied` et
  `Reason` = `RelayIdentityDenied` (`4003`, `ERR_KAZO_RELAY_IDENTITY_DENIED` :
  `Deny`, cible ou port hors de la décision, décision expirée, UDP 53, IPv6) ou
  `RelayIdentityUndecided` (`4004`, `ERR_KAZO_RELAY_IDENTITY_UNDECIDED`).
- L'OS ne garde aucune décision (ADR 0292 §2) : la Feature garde ses règles et
  les renvoie sur `4004`. Sans serveur, `DecideAsync`, `RevokeAsync` et
  `KazoRelayAudit.ReadAsync` lèvent `KazoRelayException` (`RelayNoServer`) ;
  sans l'accord de l'app sur le serveur, `RelayGrantPending`.
- `KazoRelayAudit.ReadAsync` rend le journal du serveur (7 jours, 1000 entrées
  au plus, les plus récentes d'abord) : ouvertures, fermetures, refus et
  décisions. Kazo n'écrit rien dans le journal de l'usager ; la Feature y écrit
  ce qu'elle veut.
- Dans un Web Worker, ces appels lèvent `NotSupportedException`, comme les
  sockets. Détails : [relais réseau](../dev/server-network-relay.md#identités-de-flux-dune-feature-adr-0255-adr-0292).

### WebSocket vers un vrai serveur (ADR 0235 §1)

`KazoClientWebSocket` suit `System.Net.WebSockets.ClientWebSocket` et hérite
de `WebSocket` : une app peut le passer partout où un `WebSocket` est attendu.
Chantier `real-network/1-websocket`, issue
[#395](https://github.com/Kazo-ca/Os/issues/395).

```csharp
using KazoClientWebSocket socket = new();
socket.Options.AddSubProtocol("text.ircv3.net");
await socket.ConnectAsync(new Uri("wss://irc.example.org/webirc"));   // UnauthorizedAccessException sans network.real.access
await socket.SendAsync("NICK kazo"u8.ToArray(), WebSocketMessageType.Text, endOfMessage: true);
byte[] buffer = new byte[4096];
ValueWebSocketReceiveResult received = await socket.ReceiveAsync(buffer.AsMemory());
// socket.State, socket.SubProtocol, socket.CloseStatus, socket.CloseStatusDescription
await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None);
```

- **Sans serveur.** L'OS ouvre le `WebSocket` du navigateur pour l'app
  (`AppNetworkGateway.ConnectWebSocketAsync`, un `ClientWebSocket` de .NET, qui
  est le `WebSocket` du navigateur sous WebAssembly). Il marche dans l'hôte
  Ecosystem seul ; le relais du serveur n'est pas utilisé.
- **Limites du navigateur.** Seuls les sous-protocoles se règlent
  (`Options.AddSubProtocol`) : pas d'en-têtes, de cookies ni de certificat
  client. `wss://` est obligatoire quand l'OS est servi en `https` (contenu
  mixte). Un refus du serveur, un nom inconnu ou une page qui n'accepte pas la
  mise à niveau donnent tous `WebSocketException` avec
  `WebSocketError.Faulted` et le message « Unable to connect to the remote
  server … », sans le code HTTP, comme un navigateur.
- **Hôte simulé refusé.** Une adresse du réseau simulé, de cette machine
  (`localhost`, 127.0.0.0/8) ou du domaine interne `.hack` est refusée avant
  d'ouvrir quoi que ce soit : `WebSocketException` (`Faulted`), message
  « simulated host … (issue #393) ». Le réseau simulé ne porte pas encore de
  WebSocket ([#393](https://github.com/Kazo-ca/Os/issues/393)).
- **Trafic compté.** Chaque trame passe par `MeteredWebSocket` (Platform
  Core) : la poignée de main compte le SYN, le SYN-ACK, la requête `Upgrade` et
  la réponse `101` ; chaque trame compte un segment TCP de son en-tête
  RFC 6455 (2, 4 ou 10 octets, plus 4 de masque pour une trame envoyée) et de
  ses octets, sur `eth0` et dans `rchar`/`wchar` du processus ; les tampons du
  socket (144 Kio) sont imputés au processus jusqu'à la fermeture (ADR 0068).
- **Web Worker.** La passerelle d'une app qui tourne dans un Web Worker
  (`RemoteNetworkGateway`) n'ouvre pas encore de socket, comme pour
  `KazoTcpClient.ConnectAsync` : `ConnectAsync` lève
  `NotSupportedException`.
- **Compatibilité.** `IAppNetworkGateway.ConnectWebSocketAsync` a une
  implémentation par défaut qui lève `NotSupportedException` : une passerelle
  écrite pour le SDK 3.0 compile et se charge toujours.

### Requêtes directes vers un service web (ADR 0282 §4)

`KazoDirectHttpClient` joint un vrai service web **directement**, par le
`fetch` du navigateur, sans le réseau simulé et sans le serveur Kazo : c'est
ainsi qu'un fournisseur de fichiers parle à son service en ligne. Il suit
`HttpClient` avec `HttpCompletionOption.ResponseHeadersRead` : l'appel rend la
réponse dès que les en-têtes arrivent, et le corps se lit comme un flux.
`KazoHttpClient` ne change pas et ne passe jamais en direct : une app choisit
ce client explicitement.

```csharp
using KazoDirectHttpClient client = new() { BaseAddress = new Uri("https://api.example.com/v2/") };
client.DefaultRequestHeaders["Authorization"] = $"Bearer {accessToken}";

using KazoDirectHttpResponse response = await client.GetAsync("files/list", cancellationToken);
response.EnsureSuccessStatusCode();                  // 404, 500 : une réponse, pas une exception
await using Stream body = response.Content;          // lu à mesure qu'il arrive

using KazoDirectHttpResponse created = await client.PostAsJsonAsync(
    "files", new NewFile("rapport.txt"), MyJsonContext.Default.NewFile, cancellationToken);
using KazoDirectHttpResponse uploaded = await client.PutAsync(
    "upload", KazoDirectHttpContent.FromStream(file, "application/octet-stream", file.Length), cancellationToken);
```

- **Permission.** L'app déclare la capacité dangereuse `network.direct.access`
  et chaque hôte qu'elle joint dans `directNetworkHosts` de son manifeste
  (`api.example.com`, `*.example.org` pour les sous-domaines). L'administrateur
  approuve la liste ([approbation](../dev/dangerous-capability-approval.md)).
  Le client est offert à toute app (choix du mainteneur, 2026-11-17) ; c'est
  la permission qui décide.
  Une fonctionnalité qui fournit un lecteur réseau joint les hôtes de ses
  déclarations `driveProviders`, et le serveur tapé dans un champ
  `serverAddress`, avec `drives.provide` seule (ADR 0284,
  [`drive-providers.md`](drive-providers.md#joindre-le-service)).
- **Refus.** Sans la capacité : `UnauthorizedAccessException`. Hôte non
  déclaré : `UnauthorizedAccessException` qui nomme l'hôte. Adresse `http`,
  relative sans `BaseAddress`, ou en-tête réservé au navigateur (`Host`,
  `Cookie`, `Origin`, `Referer`, `Sec-*`, `Proxy-*`…) : `ArgumentException`.
  Dans tous ces cas, rien ne part.
- **Erreurs.** Les mêmes que `KazoHttpClient` : une panne réseau, un refus
  CORS ou une erreur TLS sont pour une page la même chose (« Failed to
  fetch ») et donnent `KazoHttpRequestException` avec
  `KazoNetworkError.ConnectionFailed`. `Timeout` (100 s par défaut) borne
  l'attente des en-têtes et lève `TaskCanceledException` avec une
  `TimeoutException` à l'intérieur ; le jeton d'annulation de l'appelant
  interrompt le `fetch` et lève `TaskCanceledException`.
- **Limites du navigateur.** Le service doit autoriser l'origine de l'OS en
  CORS (avec une page isolée cross-origin, ADR 0131). Aucun cookie n'est
  envoyé, et seuls les en-têtes de réponse que le service expose sont
  visibles. Un corps de requête en flux est lu en entier par le navigateur
  avant l'envoi : une app découpe un gros envoi selon les morceaux du service.
- **Web Worker.** Dans un worker, `RemoteNetworkGateway` demande d'abord à l'OS
  la permission (opération `net.direct` : capacité et hôte vérifiés par
  `AppNetworkGateway.AuthorizeDirect`), puis envoie avec le `fetch` du worker :
  le corps ne traverse pas l'OS.
- **Trafic compté.** La requête et les en-têtes de la réponse comptent sur
  `eth0`, comme pour les autres requêtes de l'app.
- **Compatibilité.** `IAppNetworkGateway.SendDirectAsync` a une implémentation
  par défaut qui lève `NotSupportedException`.

## Apps migrées

- **Browser** : plus d'injection ; `KazoHttpClient` et un `KazoCookieContainer`
  par fenêtre. Une connexion (formulaire `POST` redirigé) arrive directement
  sur la page cible. Depuis `web/4-browser-html` (ADR 0075), le navigateur
  rend le HTML dans une iframe isolée et relaie `fetch`, XHR, liens,
  formulaires et `document.cookie` par ce même client ; `document.cookie`
  supprime un cookie expiré avec `KazoCookieContainer.Remove` ; détail dans
  [`browser-html-rendering.md`](../dev/browser-html-rendering.md).
- **`ping`** : quatre `KazoPing.SendAsync`, statistiques calculées sur les
  réponses reçues (min/moy/max/écart).
- **`curl`** : `KazoHttpClient.SendAsync` ; `-I` envoie un `HEAD` et affiche
  les en-têtes ; `-d` suit maintenant la redirection, comme `curl -L` (`-L`
  était déjà sans effet). Depuis `web/2-http-bodies` (ADR 0074 §1), `curl`
  écrit le corps brut, envoie `-d`/`--json` tels quels et, comme le vrai
  `curl`, n'échoue (code 22, sans corps) sur un statut ≥ 400 qu'avec `-f` ;
  détail dans [`http-bodies.md`](http-bodies.md).
- **`cat <url>`** : `KazoHttpClient.GetAsync`, même rendu que `curl`.
- **`nmap`** : `KazoDns` pour l'adresse, `KazoPing` pour la découverte de
  l'hôte, `KazoTcpClient` pour le sondage et `-O`. `-p 80` et `-p 80-80` sont
  équivalents pour le repli réel (un seul port).
- **`cd`** : `ShellErrorText` est passé de Platform Core au SDK
  (`Kazo.Os.AppSdk`, à côté de `IShellSession`).

`Kazo.Os.Commands` ne référence plus `Platform.Core` ni `Server.Contracts` ;
`Kazo.Os.Apps.Browser` et `Kazo.Os.Commands` sont sortis de la liste
d'exemptions de la frontière du SDK.

## Décisions

- **Échecs réseau en résultat dans la passerelle, en exceptions .NET dans les
  façades.** La passerelle reste simple à tester et à implémenter ; le code
  d'app lit comme du code .NET (`SocketException`, `HttpRequestException`).
- **`KazoTcpClient.DetectOperatingSystemAsync`**, absente de l'ADR 0056 :
  `nmap -O` en a besoin et c'est une détection par la pile TCP/IP, donc à sa
  place à côté du sondage de ports. Simulée seulement.
- **`KazoPingReply.RoundtripTime` est un `TimeSpan`**, pas des millisecondes
  entières comme `PingReply` : les latences simulées ont des décimales.
- **Gigue du ping dans l'OS**, pas dans la commande : ±5 % de la latence de
  l'hôte, déterministe et cyclique par instance, comme un vrai lien varie.
- **Pas d'option pour ne pas suivre les redirections** : aucune app n'en a
  besoin et le réseau simulé n'expose pas de requête à un seul saut pour `GET`.
- **Comptage des octets** pour `/proc/net/dev` : `AppNetworkGateway` est le
  point de passage unique. Depuis le chantier `4-proc-metrics` (ADR 0057),
  chaque méthode publique compte son échange sur `eth0` et dans `rchar`/`wchar`
  du processus de l'app (`NetworkTrafficMeter`) ; un appel refusé faute de
  capacité ne compte rien. Détails : [`system-metrics.md`](../dev/system-metrics.md).

- **Un client séparé plutôt qu'un mode de `KazoHttpClient`** (chantier
  `drive-providers/1-direct-http`, choix du mainteneur 2026-11-17).
  L'ADR 0282 §4 disait « `KazoHttpClient` gagne un mode direct ». La décision
  reste la même (fetch du navigateur, capacité dangereuse, hôtes déclarés),
  seule la forme change. `KazoHttpResponse` met tout le corps en mémoire, alors
  qu'un fournisseur de fichiers doit lire en flux de bout en bout ; et un
  client explicite évite qu'une app passe en direct sans le vouloir. Le client
  reste offert à toute app, derrière sa permission.

- **`ClientWebSocket` de .NET plutôt qu'un module JavaScript** (chantier
  `real-network/1-websocket`) : l'ADR 0235 §1 prévoyait un module JavaScript
  de Browser Infrastructure. Sous WebAssembly, `ClientWebSocket` *est* le
  `WebSocket` du navigateur (le relais l'utilise déjà dans `HttpProxyClient`),
  ouvert par l'OS et jamais par l'app : aucun JavaScript à écrire (AGENTS.md
  §I.2), les tests xUnit parlent à un vrai serveur WebSocket (Kestrel), et la
  même classe servira dans un Web Worker. `AppNetworkGateway.WebSocketConnector`
  permet aux tests de viser leur serveur.

## Liste des tâches du chantier `feature/28-relay-feature-identities`

- [x] `KazoTcpConnectOptions.FlowIdentity`, réservé aux Features qui tiennent `network.real.access` (ADR 0292 §1).
- [x] `KazoRelayIdentities.DecideAsync` et `RevokeAsync`, `KazoRelayIdentityDecision`, `KazoRelayDecisionDuration` ; `KazoRelayAudit.ReadAsync`, `KazoRelayAuditEntry`.
- [x] `KazoNetworkError.RelayIdentityDenied` et `RelayIdentityUndecided` (`AccessDenied`), méthodes par défaut d'`IAppNetworkGateway` (`NotSupportedException` dans un worker).
- [x] `AppNetworkGateway` : `IsFeature`, `UserId`, identité passée au relais, décisions et journal par `IProxyClient`.
- [x] Tests (`Wave4NetworkTests.RelayIdentities.cs`) et documentation.

## Liste des tâches du chantier `drive-providers/1-direct-http`

- [x] Capacité dangereuse `network.direct.access` et `directNetworkHosts` du manifeste (validation, schéma, Features).
- [x] Hôtes approuvés dans la configuration machine, nouvel hôte = nouvelle approbation, hôtes affichés à l'approbation.
- [x] `KazoDirectHttpClient`, `KazoDirectHttpRequest`, `KazoDirectHttpContent`, `KazoDirectHttpResponse` (`Kazo.Os.AppSdk.Net`).
- [x] `IAppNetworkGateway.SendDirectAsync` (implémentation par défaut), `AppNetworkGateway.SendDirectAsync` et `AuthorizeDirect`.
- [x] Web Worker : opération `net.direct`, envoi par le `fetch` du worker.
- [x] Tests : hôte déclaré, joker, hôte refusé, capacité absente, `http`, en-têtes réservés, JSON, flux montant et descendant, annulation, délai, refus du navigateur, `KazoHttpClient` inchangé, worker.
- [x] Documentation : ce document, `capabilities.md`, `app-model.md`, `dangerous-capability-approval.md`, `sdk-reference.md`, entrée `changes/unreleased`.

## Liste des tâches du chantier `real-network/1-websocket`

- [x] `KazoClientWebSocket` et `KazoClientWebSocketOptions` (`Kazo.Os.AppSdk.Net`), calqués sur `ClientWebSocket`.
- [x] `IAppNetworkGateway.ConnectWebSocketAsync` avec implémentation par défaut (compatibilité du SDK 3.0).
- [x] `AppNetworkGateway.ConnectWebSocketAsync` : `network.real.access`, hôte simulé refusé, `WebSocket` du navigateur.
- [x] `MeteredWebSocket` : trames comptées dans `/proc/net/dev` et `/proc/<pid>/io`, tampons imputés.
- [x] `PublicAPI.Unshipped.txt` du SDK et de Platform Core.
- [x] Tests (`Wave4NetworkTests.WebSocket.cs`) : refus sans capacité, hôte simulé refusé, échange de trames et sous-protocole avec un vrai serveur WebSocket, refus de la poignée de main, trafic compté, contexte sans WebSocket.
- [x] Documentation : ce document, `capabilities.md`, `server-network-relay.md`, `app-sdk.md`, `sdk-reference.md`, `features.md`, index, entrée `changes/unreleased`.

## Liste des tâches du chantier `rebuild/4-sdk-network`

- [x] `IAppNetworkGateway`, `KazoNetworkResult<T>`, `KazoNetworkError` et `IAppExecutionContext.Network`.
- [x] Façades `KazoDns`, `KazoPing`, `KazoHttpClient` (`KazoCookieContainer`, `KazoHttpResponse`, `KazoHttpRequestException`), `KazoTcpClient`.
- [x] `AppNetworkGateway` dans Platform Core : capacités, réseau simulé, repli réel et jeton gérés par l'OS.
- [x] Câblage dans `AppExecutionContextFactory` et l'hôte Ecosystem.
- [x] `ShellErrorText` déplacé dans le SDK.
- [x] Migration de Browser, `ping`, `curl`, `cat`, `nmap` ; `Kazo.Os.Commands` sans `Platform.Core` ni `Server.Contracts`.
- [x] Exemptions de `Kazo.Os.Apps.Browser` et `Kazo.Os.Commands` retirées.
- [x] Tests : commandes sur la passerelle réelle, façades, capacités, repli réel refusé sans `network.real.access`.
- [x] Documentation : ce document, `app-sdk.md`, `shell-interpreter.md`, index.
