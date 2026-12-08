> [English version](../../../../en/wasm/dev/adr/0292-relay-feature-identities-adjustments.md)

# ADR 0292 : identités de flux d'une Feature au relais, ajustements de la mise en œuvre de l'ADR 0255

## Statut

Acceptée le 2026-12-07.

- **Chantier :** `feature/28-relay-feature-identities` (série `feature/base`).
- **Ajuste :** l'[ADR 0255](0255-relay-identities-and-decisions-of-a-feature.md)
  §1 (qui vérifie « réservé aux Features »), §2 (API de la décision, rangement des
  enregistrements, durées, règles IPv6 et UDP, compteur, portée, codes de refus) et
  §3 (qui écrit dans le journal de l'usager). Le reste de l'ADR 0255 s'applique tel
  quel, avec les réponses 1 A et 2 A de la série 15.
- **Décisions :** questions 350 à 359, posées avant le code. Réponse du mainteneur :
  « ok, toutes en A ».

## Contexte

En comparant l'ADR 0255 au code de `feature/base` (`ab2bf0bc`), dix points restaient
ouverts :

- Le serveur ne voit que le compte et l'appareil (jeton) et l'`AppId` de la demande. Il
  ne peut pas savoir que l'app est une Feature.
- L'ADR ne nomme aucune API pour qu'une Feature envoie une décision. Elle fait réémettre
  les enregistrements d'identité par `RealNetworkGrantReconciler`, ce qui suppose que
  l'OS les garde aussi.
- Dans le domaine de synchro `grants`, l'OS lit chaque enregistrement comme un accord
  `CapabilityGrant`, et `ProxyGrantAuthority` comme l'accord d'une app : un `Deny` aurait
  l'air d'un accord. Le serveur crée sa base avec `EnsureCreated` : une nouvelle table
  n'apparaît pas dans une base existante.
- Les durées `Session` et `ProgramEnd`, la règle « toute cible IPv6 », l'UDP, la clé
  du compteur par identité, la comparaison de l'hôte dans la portée, les erreurs du SDK
  et le journal de l'usager n'étaient pas précisés.

## Décision

### 1. Qui vérifie « réservé aux Features » (350 A)

- L'**OS** vérifie : `AppNetworkGateway` n'accepte `FlowIdentity` et les décisions que
  d'une app dont le manifeste est de genre `Feature` (`IsFeature`, posé par
  `AppExecutionContextFactory`) et qui tient `network.real.access`. Sinon :
  `UnauthorizedAccessException` (« identité de flux réservée aux fonctionnalités »).
- Le **serveur** exige l'accord de l'app (synchronisé ou `GrantedApps`) avant
  d'accepter une identité, pour un flux comme pour un enregistrement. C'est la même
  confiance envers l'OS de l'appareil que pour l'ADR 0233.

### 2. API de la décision, sans copie dans l'OS (351 A)

- SDK : `KazoRelayIdentities.DecideAsync(KazoRelayIdentityDecision)` et
  `KazoRelayIdentities.RevokeAsync(identity)`, réservés aux Features. L'OS les envoie
  tout de suite à `POST /api/proxy/grants`, avec `ProxyGrantIssueRequest.Identity`.
- L'OS ne garde aucune décision d'identité, et `RealNetworkGrantReconciler` n'y touche
  pas. La Feature reste la seule à garder ses règles : sur `4004 IDENTITY_UNDECIDED`
  (serveur neuf, décision révoquée), elle renvoie sa règle « toujours » sans ouvrir de
  fenêtre, ou ouvre sa fenêtre s'il n'y en a pas.
- Sans serveur, `DecideAsync` lève `KazoRelayException` avec `RelayNoServer`, comme un
  flux.

### 3. Rangement des enregistrements (352 A)

- Le serveur range les décisions dans la table `SyncRecords`, sous le domaine
  `proxy-identities`, réservé au serveur : l'OS ne peut ni le tirer ni le pousser
  (`SyncService` ne le connaît pas). Le schéma ne change pas.
- Un enregistrement par compte, app et identité (`ProxyIdentityStore.RecordIdOf`) :
  l'usager de l'OS est gardé dans le contenu, mais ne fait pas partie de la clé, parce
  que le flux ne porte pas d'usager (ADR 0028). Chaque décision ou révocation est une
  nouvelle révision. Une demande identique à la dernière révision n'écrit rien.
- `ProxyGrantAuthority` ne lit pas ce domaine : un enregistrement d'identité ne donne
  jamais l'accord d'une app.
- L'OS relit les décisions et les flux par le journal du serveur
  (`GET /api/proxy/audit`).

### 4. Durées (353 A)

- `Session` et `ProgramEnd` exigent une date limite (`ExpiresUtc`). Le serveur la
  plafonne à 24 h après l'envoi. `Always` n'en a pas (une date envoyée est ignorée).
- Une décision dont la date est passée refuse le flux avec `4003 IDENTITY_DENIED`
  (raison « expired »), comme l'ADR 0255 le dit pour une décision expirée.

### 5. IPv6 (354 A)

- Pour un flux avec identité, une adresse IPv6 littérale est refusée (`4003`). Pour un
  nom, le relais ne garde que les réponses IPv4, et refuse (`4003`) s'il n'y en a
  aucune.

### 6. UDP (355 A)

- Seul UDP 53 est refusé (`4003`) pour un flux avec identité. Le reste de l'UDP suit la
  politique des apps : par défaut, seul le port 123 reste ouvert.

### 7. Compteur par identité (356 A)

- Le compteur de `MaxStreams` est tenu en mémoire par appareil, app et identité, comme
  celui de l'appareil. Par défaut, 2 flux (`Quotas:MaxStreamsPerIdentityDefault`,
  réponse 1 A) et le délai d'inactivité de l'appareil. Les valeurs envoyées par la
  Feature sont plafonnées par celles de l'appareil.

### 8. Portée (357 A)

- `Scope` vaut `null` ou une liste vide pour « toute destination », sinon au plus
  64 entrées `hôte:port`. L'hôte est comparé exactement à celui de la demande, sans
  tenir compte de la casse (nom ou IP littérale, tel que la Feature l'envoie), et le
  port aussi. Pas de joker.

### 9. Codes de refus (358 A)

- Fermeture `4003` avec `IDENTITY_DENIED`, ou `4004` avec `IDENTITY_UNDECIDED`, dans la
  raison (`ProxyErrorCode.IdentityDenied`, `IdentityUndecided`). L'OS les traduit en
  `KazoNetworkError.RelayIdentityDenied` et `RelayIdentityUndecided`
  (`ERR_KAZO_RELAY_IDENTITY_DENIED`, `ERR_KAZO_RELAY_IDENTITY_UNDECIDED`).
  `KazoTcpClient` lève alors `KazoRelayException`, avec `SocketError.AccessDenied`.
- Un enregistrement de décision refusé (forme, accord absent) répond `403` avec
  `GRANT_MISSING` ou `400` avec `MALFORMED_REQUEST`.

### 10. Journal de l'usager (359 A)

- Kazo fournit seulement `GET /api/proxy/audit?appId=&identity=` (accord de l'app
  requis, 7 jours, 1000 entrées au plus, les plus récentes d'abord) et
  `KazoRelayAudit.ReadAsync(identity)` (Features). Os-x86 écrit ce qu'il veut dans le
  journal de l'usager. Sans `identity=`, la route rend les entrées de toutes les
  identités de l'app.

## Conséquences

- Contrats : `ProxyStreamRequest.Identity`, `ProxyStreamRoutes.IdentityParameter` et
  `AuditPath`, `ProxyStreamCloseCodes.IdentityDenied` et `IdentityUndecided`,
  `ProxyErrorCode.IdentityDenied` et `IdentityUndecided`,
  `ProxyGrantIssueRequest.Identity/Decision/Scope/Until/ExpiresUtc/Limits`,
  `ProxyIdentityLimits`, `ProxyIdentities` (forme d'une identité), `ProxyAuditEntry` et
  `ProxyAuditResponse`.
- Serveur : `ProxyIdentityStore`, `ProxyGrantIssuer` (branche identité),
  `ProxyService` (vérification, limites, règles, journal), `ProxyAuditReader`,
  `ProxyRelayPolicy.MaxStreamsPerIdentityDefault`.
- OS : `KazoTcpConnectOptions.FlowIdentity`, `IProxyClient.ReadAuditAsync`,
  `AppNetworkGateway.IsFeature` et `UserId`, `KazoRelayIdentities`,
  `KazoRelayAudit`, deux valeurs de `KazoNetworkError`.
- Un processus dans un Web Worker n'a pas ces trois appels (ni les sockets) :
  `NotSupportedException`, comme `ConnectTcpAsync`.
