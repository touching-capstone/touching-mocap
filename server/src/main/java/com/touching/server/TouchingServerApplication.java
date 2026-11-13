package com.touching.server;

import org.springframework.boot.SpringApplication;
import org.springframework.boot.autoconfigure.SpringBootApplication;
import org.springframework.boot.context.properties.ConfigurationPropertiesScan;

/** 터칭 앱 서버. 지금: LiveKit 입장권(토큰) 발급. 이후: 로그인, 레슨 방, 클립 저장 (server/CLAUDE.md) */
@SpringBootApplication
@ConfigurationPropertiesScan
public class TouchingServerApplication {

	public static void main(String[] args) {
		SpringApplication.run(TouchingServerApplication.class, args);
	}

}
