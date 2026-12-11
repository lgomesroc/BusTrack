# Funcionalidades

## Visão geral

O BusTrack é uma aplicação para gerenciamento de transporte coletivo. A V1 reúne autenticação, gerenciamento operacional e recursos administrativos para ônibus, motoristas, rotas, passageiros, viagens e manutenções.

Esta documentação descreve as funcionalidades da aplicação e as regras de negócio implementadas. Recursos planejados para versões futuras não devem ser apresentados como funcionalidades concluídas da V1.

---

## Listas operacionais

As principais listas operacionais do frontend possuem filtros e paginação para evitar tabelas extensas e facilitar a consulta conforme a quantidade de registros cresce.

A V1 contempla:

- filtro e paginação de ônibus;
- filtro e paginação de motoristas;
- filtro e paginação de passageiros;
- filtro por status e paginação de viagens;
- filtro e paginação de manutenções;
- exibição de até 10 registros por página;
- retorno à primeira página quando um novo filtro é aplicado;
- mensagens específicas quando o filtro não encontra registros.

A paginação atual é aplicada no frontend sobre os dados retornados pela API. Ela melhora a usabilidade das telas e evita a renderização de listas completas, mas não substitui a paginação no backend para volumes muito grandes.

### Filtros disponíveis

- **Ônibus:** número, placa e modelo;
- **Motoristas:** nome e CPF;
- **Passageiros:** nome, CPF, e-mail e telefone;
- **Viagens:** status;
- **Manutenções:** serviço, status e ônibus.

---

## Ônibus

O sistema permite:

- cadastrar ônibus;
- consultar a lista de ônibus;
- consultar um ônibus específico;
- editar ônibus;
- excluir ônibus;
- associar ônibus às viagens;
- associar ônibus às manutenções;
- verificar a disponibilidade do ônibus para operações planejadas.

A disponibilidade de um ônibus considera as viagens e as manutenções ativas que utilizam o mesmo veículo, conforme as regras de validação implementadas no backend.

---

## Motoristas

O sistema permite:

- cadastrar motoristas;
- consultar a lista de motoristas;
- consultar um motorista específico;
- editar motoristas;
- excluir motoristas;
- associar motoristas às viagens;
- utilizar o motorista como recurso para verificar conflitos de horário entre viagens.

Um motorista não deve ser alocado em duas viagens com intervalos operacionais sobrepostos.

---

## Rotas

O sistema permite:

- cadastrar rotas;
- consultar a lista de rotas;
- consultar uma rota específica;
- editar rotas;
- excluir rotas;
- utilizar rotas nas viagens.

---

## Passageiros

O sistema permite:

- cadastrar passageiros;
- consultar a lista de passageiros;
- consultar um passageiro específico;
- editar passageiros;
- excluir passageiros;
- associar passageiros às viagens;
- consultar os passageiros relacionados a uma viagem.

A associação entre passageiro e viagem é mantida separadamente do cadastro do passageiro.

---

## Viagens

Uma viagem reúne as informações necessárias para representar uma operação de transporte.

O sistema permite:

- cadastrar viagens;
- consultar a lista de viagens;
- consultar uma viagem específica;
- consultar os detalhes da viagem;
- editar viagens conforme as regras de status;
- excluir viagens conforme as permissões aplicáveis;
- associar ônibus;
- associar motorista;
- associar rota;
- associar passageiros;
- aplicar as regras relacionadas à capacidade de passageiros;
- informar a data e o horário previstos de saída;
- definir a duração planejada da viagem em minutos;
- registrar o início efetivo da viagem;
- registrar a data e o horário reais de chegada;
- registrar a duração real da viagem;
- registrar a quantidade de passageiros transportados;
- impedir conflitos de horário para o mesmo ônibus;
- impedir conflitos de horário para o mesmo motorista;
- impedir a alocação de ônibus indisponíveis por manutenção ativa;
- controlar o ciclo de vida da viagem entre `Agendada`, `Em andamento`, `Concluída` e `Cancelada`;
- consultar o histórico de auditoria das operações da viagem.

### Duração planejada

A duração planejada representa o intervalo estimado de operação da viagem. Ela é utilizada para determinar o horário previsto de término e verificar a disponibilidade dos recursos envolvidos.

A duração planejada deve ser maior que zero e não pode ultrapassar 1.440 minutos.

O intervalo da viagem é calculado a partir do horário previsto de saída e da duração planejada. As validações de conflito entre viagens consideram o intervalo operacional da viagem.

### Status das viagens

Os status operacionais são:

- **Agendada:** a viagem está planejada e ainda não começou;
- **Em andamento:** a operação da viagem foi iniciada;
- **Concluída:** a viagem foi encerrada com os dados reais exigidos;
- **Cancelada:** a viagem foi cancelada.

As transições de status obedecem às regras de negócio da aplicação.

Uma viagem agendada pode iniciar no horário previsto de saída ou depois dele. Uma viagem não pode ser iniciada antes do horário previsto.

Para concluir uma viagem, é necessário informar a chegada real, uma quantidade positiva de passageiros e uma duração compatível com o tempo decorrido entre o início e a chegada.

Viagens concluídas ou canceladas não podem ter seus dados alterados pelas operações de atualização de viagem.

### Conflitos de recursos

Antes de permitir a alocação de um ônibus ou motorista, o backend verifica se existem outras viagens com intervalos operacionais sobrepostos que utilizem o mesmo recurso.

Essa validação evita que o mesmo ônibus ou motorista seja reservado para operações incompatíveis.

### Disponibilidade por manutenção

A alocação de um ônibus também considera a existência de manutenções com status `Agendada` ou `Em andamento`.

Na validação atualmente implementada, a manutenção ativa bloqueia o ônibus na data correspondente ao serviço. Manutenções concluídas ou canceladas não mantêm esse bloqueio.

Essa verificação por data não deve ser confundida com uma validação completa de sobreposição entre os intervalos de uma viagem e de uma manutenção.

---

## Auditoria de operações

A V1 possui auditoria das operações importantes realizadas nas viagens.

Para viagens, são registrados:

- criação;
- alteração de dados;
- mudança de status;
- cancelamento;
- exclusão;
- usuário responsável pela operação, quando identificado;
- data e hora UTC da operação;
- snapshot do registro;
- campos que foram alterados, com valor anterior e novo valor quando aplicável;
- justificativa, quando informada.

As informações de auditoria são persistidas separadamente dos documentos operacionais, preservando o histórico mesmo quando o registro principal sofre alterações posteriores.

O histórico de auditoria de viagens é disponibilizado por endpoint específico e seu acesso é restrito a administradores (`ADMIN`).

A auditoria de manutenções não é considerada concluída nesta integração.

---

## Manutenções

O sistema permite gerenciar as manutenções associadas aos ônibus.

As informações de uma manutenção incluem:

- ônibus relacionado;
- tipo de serviço;
- descrição;
- data do serviço;
- horário previsto de início;
- duração planejada em minutos;
- custo;
- status;
- data de conclusão, quando aplicável;
- informações de exclusão lógica, quando aplicável.

### Duração planejada da manutenção

A duração planejada define o intervalo previsto durante o qual o ônibus ficará reservado para a manutenção.

O intervalo pode ser representado a partir da data do serviço, do horário previsto de início e da duração planejada.

A duração deve ser positiva para representar um intervalo operacional válido.

A existência desses dados não significa, por si só, que todas as validações de conflito entre manutenção e viagem considerem a sobreposição completa dos horários.

### Status das manutenções

Os status operacionais considerados nas verificações de disponibilidade são:

- **Agendada:** a manutenção está planejada;
- **Em andamento:** a manutenção está em execução;
- **Concluída:** a manutenção foi encerrada;
- **Cancelada:** a manutenção foi cancelada.

Manutenções concluídas, canceladas ou excluídas logicamente não devem bloquear novos intervalos como se fossem manutenções ativas.

As operações de criação, consulta, atualização e exclusão devem respeitar as permissões e as regras de negócio aplicáveis ao módulo. O sistema também permite registrar custos de manutenção.

---

## Relatórios operacionais

O administrador pode consultar um relatório consolidado informando uma data inicial e uma data final.

O relatório apresenta:

- quantidade total de viagens no período;
- viagens concluídas;
- viagens canceladas;
- viagens agendadas;
- viagens em andamento;
- utilização dos ônibus, com quantidade de viagens e viagens concluídas por ônibus;
- quantidade de viagens por motorista e quantidade de viagens concluídas;
- custo total das manutenções no período;
- custo total e quantidade de manutenções por ônibus.

A consulta é disponibilizada pelo endpoint:

`GET /api/OperationalReports?startDate=YYYY-MM-DD&endDate=YYYY-MM-DD`

O endpoint exige a role `ADMIN`.

O período é inclusivo: a data inicial e a data final fazem parte da consulta. As viagens são consideradas pela data e horário de saída e as manutenções pela data do serviço.

### Exportação dos relatórios

Os relatórios podem ser exportados em formato CSV para utilização externa.

A exportação contempla:

- resumo das viagens por status do período;
- utilização dos ônibus;
- viagens por motorista;
- custos de manutenção por ônibus.

Os arquivos são gerados no navegador com o período selecionado no nome do arquivo.

O CSV utiliza BOM UTF-8 para preservar a acentuação em programas como o Excel e realiza o tratamento de vírgulas, aspas e quebras de linha.

Os botões de exportação ficam desabilitados quando a seção correspondente não possui dados. A exportação não cria dados adicionais no banco de dados.

Os relatórios são calculados a partir dos dados operacionais existentes. Não há armazenamento separado de dados de relatório.

---

## Contas e autenticação

A V1 possui os seguintes recursos:

- criação de conta;
- login;
- logout;
- alteração de senha;
- recuperação de senha;
- redefinição de senha;
- histórico de senhas;
- política de senhas;
- autenticação por JWT;
- autorização por roles `USER` e `ADMIN`;
- bootstrap controlado do primeiro administrador.

O cadastro público cria contas com role `USER`. A role não é definida pelo cliente.

---

## Sessões e presença do usuário

A V1 possui controle de sessão e presença do usuário.

O sistema permite:

- manter a sessão autenticada no navegador;
- compartilhar a sessão entre abas do mesmo navegador;
- permitir sessões independentes em navegadores diferentes;
- impedir mais de uma sessão ativa no mesmo navegador, conforme as regras implementadas;
- identificar o navegador associado à sessão;
- controlar a validade da sessão;
- controlar a inatividade;
- detectar a presença do usuário;
- encerrar a sessão quando a comunicação necessária com a aplicação é perdida.

O token de acesso é mantido em `sessionStorage` no frontend.

---

## Dashboard

O Dashboard é o ponto central da área autenticada.

### Usuário comum

O usuário acessa as funcionalidades permitidas pela role `USER`.

### Administrador

O administrador possui acesso ao Dashboard administrativo, incluindo informações administrativas e recursos de gerenciamento e consulta de usuários.

O Dashboard administrativo contempla:

- visualização de usuários;
- pesquisa de usuários;
- paginação;
- informações de usuários online e presença;
- indicadores administrativos disponibilizados pela API.

---

## Navegação

A aplicação possui navegação entre os módulos e tratamento específico dos botões Voltar e Avançar do navegador.

O `AuthenticationGuard` protege as rotas autenticadas. O `BrowserNavigationGuard` trata a navegação pelos controles do navegador conforme as regras da aplicação.

---

## Disponibilidade dos serviços

A aplicação monitora a disponibilidade dos serviços necessários ao funcionamento do sistema.

Quando uma sessão autenticada perde a comunicação necessária com a aplicação, o frontend trata a situação conforme as regras de sessão e disponibilidade.

---

## Controle de acesso

A autorização é aplicada no backend e não depende somente da interface Angular.

A interface pode ocultar ações que o usuário não possui permissão para executar, mas a API continua sendo a autoridade para autorização.

As operações permitidas para `USER` e `ADMIN` são definidas pelas regras atuais dos endpoints. A proteção também deve abranger rotas antigas ou alternativas que representem a mesma operação.

---

## Funcionalidades contempladas na V1

A V1 contempla os módulos e recursos implementados de:

- autenticação e contas;
- recuperação e alteração de senha;
- política e histórico de senhas;
- JWT e autorização;
- controle de sessão;
- múltiplos navegadores e abas;
- presença do usuário;
- controle de inatividade;
- Dashboard de usuário;
- Dashboard administrativo;
- gerenciamento de usuários;
- gerenciamento de ônibus;
- gerenciamento de motoristas;
- gerenciamento de rotas;
- gerenciamento de passageiros;
- gerenciamento de viagens;
- ciclo de vida e transições de status das viagens;
- duração planejada e dados reais das viagens;
- detalhes de viagem;
- relações entre passageiros e viagens;
- detecção de conflitos de ônibus e motoristas entre viagens;
- integração entre manutenção e disponibilidade de ônibus;
- gerenciamento de manutenções;
- duração planejada das manutenções;
- auditoria das operações importantes de viagens;
- relatórios operacionais;
- exportação dos relatórios operacionais em CSV;
- controle de permissões;
- navegação da aplicação;
- monitoramento de disponibilidade;
- filtros e paginação das listas operacionais.

A documentação funcional não substitui a execução de testes. A conclusão técnica de cada funcionalidade deve ser confirmada pelos testes unitários, de integração e pela validação dos fluxos relevantes da aplicação.

O foco da V1 é oferecer um fluxo operacional completo, com regras de negócio e rastreabilidade das operações importantes, evitando ampliar o escopo com módulos que não sejam necessários para o objetivo principal do sistema.

---

## Roadmap da V2

Os recursos abaixo são possibilidades de evolução futura e não devem ser considerados funcionalidades concluídas da V1 sem implementação e validação específicas:

- login e autenticação com Google;
- autenticação multifator (MFA/2FA);
- reCAPTCHA;
- adoção de cookies como mecanismo de autenticação e sessão, caso essa arquitetura seja escolhida;
- paginação server-side para volumes muito grandes;
- novas extensões de segurança e autenticação;
- novas extensões dos módulos operacionais conforme a necessidade do produto.