FROM node:24-bookworm-slim
WORKDIR /app
COPY --chown=node:node package.json *.mjs catalogue.json ./
RUN mkdir -p /app/data && chown node:node /app/data
USER node
ENV HOST=0.0.0.0 PORT=8787 DATABASE_PATH=/app/data/demo.sqlite
EXPOSE 8787
CMD ["node", "server.mjs"]
