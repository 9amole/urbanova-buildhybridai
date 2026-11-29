# Hosted stack on AWS (competition edition)

One EC2 server (Ubuntu 24.04, m7i.large, eu-north-1) runs, with Docker Compose:
`caddy` (HTTPS, Let's Encrypt via sslip.io) → `api` (.NET, Production) → `sqlserver` (SQL Server 2022 Express) and
`engine-workflow` (the URBANOVA engine's workflow API, same code as `ai-engine/`). The web app is on Firebase Hosting
and calls `https://<elastic-ip-with-dashes>.sslip.io`. Only ports 80 and 443 are public; SSH is limited to one IP.

## Deploy
1. Copy the engine model to the server: `scp ai-engine/urbanova/models/feature_classifier.joblib ubuntu@<ip>:~/`
2. Copy this folder: `scp -r deploy/aws ubuntu@<ip>:~/deploy-aws`
3. `ssh ubuntu@<ip> sudo bash ~/deploy-aws/bootstrap.sh <ip-with-dashes>.sslip.io <google-web-client-id>`

Secrets (SQL password, JWT key, OTP pepper, bridge key) are generated on the server into `/opt/urbanova/deploy/aws/.env`
(mode 600). Optional AI on the engine: add `URBANOVA_LLM_GROQ_API_KEY=...` to that file yourself, then
`docker compose -f deploy/aws/docker-compose.prod.yml --env-file deploy/aws/.env up -d`.

## Update
`ssh ubuntu@<ip>`, then `cd /opt/urbanova && sudo git pull && sudo docker compose -f deploy/aws/docker-compose.prod.yml --env-file deploy/aws/.env up -d --build`

## Limits
- Sign-in is with Google (no mail server, so email codes are not delivered).
- The engine runs at most two analyses at once; others wait or get "busy".
- The contract 2.0 engine service is not run here (it requires HTTPS between services in Production).

## After judging (stop the costs)
`aws ec2 terminate-instances --instance-ids <id> --profile urbanova --region eu-north-1` and
`aws ec2 release-address --allocation-id <eipalloc-id> --profile urbanova --region eu-north-1`.
