//! Prova de conceito da Fase 14: parte do núcleo do Gueibs Optimizer portada para Rust.
//! `registry`: escrita com backup do valor anterior (tipo, bytes, se existia e a primeira chave criada) e desfazer exato.
//! `powercfg`: leitura da saída de `powercfg /qh`, independente de idioma (só GUIDs e números 0x...).
//! Os testes de registro real usam uma subchave de teste em HKCU apagada no fim.

pub mod powercfg;
pub mod registry;
