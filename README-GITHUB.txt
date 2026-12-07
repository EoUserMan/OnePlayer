COMO COMPILAR PELO GITHUB (SEM PC)

1. Extraia o ZIP no celular.
2. Crie um repositório NOVO no GitHub (pode ser privado).
3. Envie TODOS os arquivos e pastas de dentro de OnePlayer-experimental para a raiz do repositório.
   IMPORTANTE: a pasta .github/workflows deve ficar na raiz como .github/workflows/build.yml.
   O arquivo OnePlayer.csproj também deve ficar na raiz.
4. Abra a aba Actions do repositório.
5. Se o GitHub pedir, habilite Actions para o repositório.
6. Escolha o workflow "Build OnePlayer" e toque em "Run workflow".
7. Abra a execução concluída (verde). Na seção Artifacts, baixe "OnePlayer-experimental".
8. Extraia o ZIP baixado. Ele deve conter OnePlayer.dll.
9. Só então copie a DLL para BepInEx/plugins no Android, mantendo backup e testando em sala privada.

Se a compilação falhar:
- Abra a execução em Actions e copie o trecho vermelho do log, especialmente as linhas error CS... ou NU... .
- Envie o erro aqui para ajustar o projeto.

AVISOS
- Este workflow apenas COMPILA o código; não prova que os patches funcionam dentro do jogo.
- O projeto usa referências do APK antigo para algumas DLLs do runtime. Se houver incompatibilidade, será necessário substituir pelas DLLs correspondentes da instalação atual.
- Não publique nem use em partidas públicas. Teste apenas em sala privada.
