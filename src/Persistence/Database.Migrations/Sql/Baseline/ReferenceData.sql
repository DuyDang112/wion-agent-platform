-- Keep the original canonical model and price bytes.
-- Preserve exact canonical JSON (decimal scale is significant for manifest digests).
INSERT INTO execution.platform_model_catalog(model_version,price_version,model_json,price_json,model_digest,price_digest)
SELECT model_version::uuid,price_version::uuid,model_json,price_json,
       encode(sha256(convert_to(model_json,'UTF8')),'hex'),
       encode(sha256(convert_to(price_json,'UTF8')),'hex')
FROM (VALUES
 ('50000000-0000-4000-8000-000000000001','60000000-0000-4000-8000-000000000001',
  '{"Provider":"mock","Model":"refund-advice-v1","MaxOutputTokens":128,"PriceVersionId":"60000000-0000-4000-8000-000000000001"}',
  '{"PriceVersionId":"60000000-0000-4000-8000-000000000001","MaxInputTokens":512,"MaxOutputTokens":128,"InputUsdPerToken":0.00001,"OutputUsdPerToken":0.00002,"MaximumUsd":0.00768}'),
 ('50000000-0000-4000-8000-000000000002','60000000-0000-4000-8000-000000000002',
  '{"Provider":"openai","Model":"gpt-5.4-mini-2026-03-17","MaxOutputTokens":512,"PriceVersionId":"60000000-0000-4000-8000-000000000002"}',
  '{"PriceVersionId":"60000000-0000-4000-8000-000000000002","MaxInputTokens":400000,"MaxOutputTokens":512,"InputUsdPerToken":0.00000075,"OutputUsdPerToken":0.00000450,"CachedInputUsdPerToken":0.000000075,"MaximumUsd":0.30230400}')
) AS seed(model_version,price_version,model_json,price_json);

INSERT INTO execution.worker_pool_topology(pool, shard_count) VALUES
    ('agent', 1), ('dispatch', 1), ('operator', 1), ('task', 1);
